"""Egress switched on: a place's check also runs the building-code rules of the state law it inherits (New York's
house code for Ithaca) on the parts the interior measuring gives (model_measurement.interior). Plain code, no AI.

    found = laws("regulations/jurisdictions/new_york/ithaca_city")   # the place's inherited rulebooks, checked
    got = check(found, interior, values, allowed)                    # rows, items and one section per law
    add_to_view(view, got, place_name)                               # the panel's items, groups, state, summary

One check, one result, grouped by law (Ben, 2026-11-12: zoning and egress are two separate results; the design doc
§11): the view's `sections` are "Zoning (City of Ithaca)" and "Egress (NY State Residential Code 2025)", each with
its own state. Its items join the panel's, in a group of their own, so the design's one state (present.state) is
the most cautious of both:

- **No interior read** (no interior description, or one whose `rooms` list is empty): each law is one item, "waiting, no rooms
  drawn yet", not checked. Never a pass and never a fail; the design is then needs review at best, and the summary
  says "Egress waiting: no rooms drawn yet", so it never reads as all complying while egress waits. Zoning's own
  section can still say it complies; then the headline is "Zoning complies · Egress waiting: no rooms drawn yet",
  shown in a neutral grey "waiting" style with no "?" (`waiting_only`, choice B: Ben, 2026-11-15), the state still
  needs review.
- **An interior read:** every rule's rows (design_checker/each_part.py, the same outcome() as zoning's), each item
  naming its part ("Bedroom 2 › Window 5"), the code section and the rule's exact quote, and for a fail the change
  the rule asks ("sill height 48 in, needs ≤ 44 in"). A measure the measuring left without a value, or gave a reason
  for, needs review with that reason (each_part.cautious), unless the part fails whatever it is (2026-10-21).
- **Rules that don't pass the rule checks** (`python -m rule_format`'s, as zoning's rulebook must): one item, needs
  review, naming the problem; never a row from them. Zoning is still checked.
- **Sections not checked yet** (Ben, 2026-11-15): the law's pieces labeled rule or flag that have no rules in the rulebook
  (the generated 6_coverage_report/<book>.rules.yaml's `not_checked_yet`, never a list in code) are one needs-review
  item, "Not checked yet by Gordium: window fall protection (R321.2.1), hallway width (R318.6) and 84 more: review
  these", every one listed in its detail; so the law never reads as complying while whole sections were
  never checked (principle 4). A piece the list says has rules but none of them is in the rules loaded counts as not
  checked, and a list that can't be read is itself needs review. While the law waits it stays waiting: the waiting
  row's detail lists them instead.

Loading is by place: a place's `inherits` (rule_format/place.py) names the state law folders, and each one's
rulebook is building_code_rulebook's. A state folder is never checked on its own (refuse_state_alone).
Design: docs/decisions/2026-11-12_building_code_text.md (item 6), docs/interior/interior_measurements.md.
"""

import copy
import hashlib
import json
import math
import pickle
import re
import threading
from collections import OrderedDict
from pathlib import Path

from model_measurement.interior import measure as measure_interior
from model_measurement.interior.read import FORMAT as INTERIOR_FORMAT
from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.interior import has_none, moot, none_readings, openings_left_out, openings_left_out_in
from model_measurement.building_words import noun as building_noun, of_building
from model_measurement.interior.windows import COMPLETE_PART, measure_windows
from model_measurement.interior.work_area import ADDITION_KIND as ADDITION_ROOM, KIND as WORK_AREA_ROOM, \
    OCCUPANCY_KIND as OCCUPANCY_ROOM, WINDOW_AS, addition_rooms, occupancy_rooms, work_area_rooms
import model_measurement.interior as interior_landing
from model_measurement.routes import measure as measure_routes
from model_measurement.routes import LEVEL_READINGS, confirm_level_changes, outdoor, room_use, stair_rooms, work_area
from rule_format import parts as part_rules
from rule_format import readings as shown_readings
from rule_format.formula import names as formula_names
from rule_format.labels import load_pieces
from rule_format.place import place as place_of
from rule_format.published import PUBLISH, frozen, unreadable as _unreadable   # the validation, frozen (published.py)
from rule_format import revalidation                               # the worker publishing a stale one again (GOD-185)
from rule_format.rulebook import REPO, STATE_SETTINGS, cited_folders, generated_name, joined_rulebook, load

from design_checker import (code_scope, each_part, escape_openings, existing_work, occupant_load, present, recorders,
                             set_aside, setup_facts, units_at_most)

WAITING = "waiting"                                 # a law's section state while no interior is read
WAITING_REASON = "no rooms drawn yet"              # why a law waits: its waiting item's own `waiting` (the headline's words)
WAITING_WORDS = "waiting, " + WAITING_REASON
WAITING_WHY = ("Escape windows (size and sill), stairs (risers, treads, headroom, width) and the exit door are checked "
               "once the rooms are drawn; handrails, guards and sleeping lofts aren't read from the drawing yet, so "
               "their rules will need review. Until then this is not a pass")
BAD_RULES = "The {title} rules don't pass the rule checks (python -m rule_format), so none of them was used: {why}"
# the law's rules are checked once and frozen (rule_format/published.py): a certificate that is missing or no longer
# matches the files gives no rules, never a check against rules no one validated
UNPUBLISHED = ("None of the {title} rules was used: they are validated once and frozen, and the frozen copy can't be "
               "used ({why}). Review this law yourself")
# the worker publishing a stale certificate again in the background (rule_format/revalidation.py, GOD-185 part 3): until
# it is done the law's rules aren't used (one needs-review item, never a pass); the next check once it is has the rows
REVALIDATING_NAME = "{short} rules: being re-validated"
REVALIDATING = ("Rules being re-validated: review for now. Gordium validates the {title} rules before using any, and "
                "it is validating them again now ({why}); none of them was used in this check. Run the check again in a few minutes for the full rows")
REVALIDATION_FAILED = "None of the {title} rules was used: they couldn't be validated ({why}). Review this law yourself"
# ... and never once Gordium's files changed on disk since the worker started: it holds the code and law it read then
# (rule_format/revalidation.py), so rules are never checked by a worker holding another version of either
RESTART_NAME = "{short} rules: restart to use them"
RESTART = "{words}. None of the {title} rules was used in this check, so review this law for now ({why})"
# why the law didn't run, in a few words, for the pane's line under the verdict ("Not checked: NY Building Code 2025
# (egress didn't run: …)", Revit CodeBookRun.DownOf): what to do, where it isn't the rules that are wrong (live check
# of #653: "its rules couldn't be used" read like a broken install, the restart hidden in the law's own row)
REVALIDATING_DOWN = "its rules are being re-validated; run the check again in a few minutes"


def _down_of(restart: str) -> str:
    """The restart words as the pane's line under the verdict, inside its own brackets ("egress didn't run: ..."):
    a semicolon for the colon (two clauses: never a comma splice, GOD-222) and no brackets of their own. Raises if the
    words no longer read as expected."""
    lead, sep, rest = restart.partition(": close and reopen Revit (or Rhino)")
    if not sep:
        raise ValueError(f"restart words not as the pane line expects: {restart!r}")
    return f"{lead}; close and reopen Revit or Rhino{rest}"
NO_RULES = "No rulebook in {folder}/5_building_code_rules/: nothing of this law was checked"
INTERIOR_PROBLEM = "The interior drawing: {why}"
SKIPPED = ("{name} is marked as an escape opening but isn't checked: {why}. An escape opening may also be required in a "
           "{where} (R319.1), which {are} read from the drawing yet: review it")
# the spaces R319.1 also asks for one in, unless the description says (as a settled claim) the house has none
SKIPPED_SPACES = (("basement", "basement"), ("habitable_attic", "habitable attic"),
                  ("sleeping_loft", "room a sleeping loft is open to"))
SKIPPED_ALL_CLAIMED = ("{name} is marked as an escape opening but isn't checked: {why}. The description says the house "
                       "has no basements, no habitable attics and no sleeping lofts, the other spaces R319.1 asks for "
                       "one in: review it")
NOT_PER_PART = ("this rule isn't written to be checked part by part (each room, door or stair), and a state law's "
                "rules are checked only that way: it isn't checked, so review it")
COVERAGE = "6_coverage_report/*.rules.yaml"      # which pieces labeled rule have rules (python -m section_labeling coverage)
NAMES = "section_names.yaml"                      # plain names for them, by hand (wording only)
NOT_YET_ID = "not_checked_yet"
NOT_YET_NAME = "Not checked yet by Gordium: {first}{more}: review these"
NOT_YET_WHY = ("Gordium doesn't check these sections of the {title} yet, so it never says {short} complies while any "
               "is left. Review each: {all}.")      # {short}: state.yaml's complies_words, else the title's word
NOT_YET_WAITING = ". Not checked yet by Gordium, even once the rooms are drawn (review these): {all}"
NO_COVERAGE = ("Gordium can't tell which sections of the {title} it doesn't check yet ({why}): review the whole law")
NOTHING_APPLIED = ("None of the {title} rules applied to the parts drawn (every one not applicable): nothing of this law "
                   "was checked, so review it")
SECTIONS = "sections"             # an item's `open` for the sections not checked yet (design_checker/grouping.py)
# what the interior description says the house has none of: one item per claim, never hidden, counted toward nothing
HAS_NONE_ID = "has_none"
HAS_NONE_NAME = "{words}: not applicable"
HAS_NONE_WHY = "Not applicable: {said} ({source}). The rules this sets aside: {rules}"
# a claim that rests on a reading of the law, not on the drawings alone: shown as one to confirm (needs review)
HAS_NONE_READING_NAME = "{words}: not applicable if this reading is confirmed"
HAS_NONE_READING_WHY = ("Confirm: {said}, a reading to confirm ({source}). If it is right, these rules don't apply: "
                        "{rules}")
HAS_NONE_NO_RULES = "none of the rules checked turns on it"
# the blank escape-opening and exit-door marks the law makes moot (model_measurement/interior/moot.py; the labelling
# decision, 2026-12-05): one item per kind, never hidden, counted toward nothing (as an architect's No gives no row),
# each element with why (the labelling eval, 2026-12-06: the set-aside list reached no one)
SET_ASIDE_ID = "set_aside"
SET_ASIDE_NAME = {"emergency_escape_opening": "{n} {noun} not asked as {an}escape opening{s}: not needed",
                  "egress_door": "{n} {noun} not asked as the exit door: not needed"}
SET_ASIDE_NOUN = {"emergency_escape_opening": ("window or door", "windows and doors"), "egress_door": ("door", "doors")}
SET_ASIDE_WHY = ("Not checked as {what}, and not asked, because the law decides it: {each}. Each mark was left blank; "
                 "one you set is read as you set it")
SET_ASIDE_WHAT = {"emergency_escape_opening": "an emergency escape and rescue opening",
                  "egress_door": "the required exit door"}
ORDER = {present.FAILS: 0, present.REVIEW: 1, present.NOT_CHECKED: 2, present.MET: 3, present.COMPLIES: 4,
         present.NOT_APPLICABLE: 5}


def refuse_state_alone(jurisdiction) -> None:
    """A state law folder (one with a state.yaml) is no place: its rules are checked only through a place that
    inherits it (building_code_text decision, item 6). Named as the lot's jurisdiction, it is refused in words."""
    folder = _folder(jurisdiction)
    if (folder / STATE_SETTINGS).is_file():
        raise ValueError(f"{folder.name.replace('_', ' ')} is a state's law, not a place: its rules are checked only "
                         "for a lot in a place that inherits them (its jurisdiction.yaml `inherits:`)")


def _folder(jurisdiction) -> Path:
    p = Path(jurisdiction)
    return p if p.is_absolute() else REPO / p


def laws(jurisdiction) -> dict:
    """The place and every state law it inherits, ready to check: {"place": its name, "folder": its folder (the code
    choice reads its uses.yaml names), "laws": [{key, title, short, folder, rulebook, rules, problems, section_of,
    documents, kinds, unpublished}]}. The validation is read frozen (rule_format/published.frozen: the certificate
    `python -m rule_format publish` wrote, checked against every file it was worked out from); a certificate that is
    missing or stale gives no rules and says so (`unpublished`), as a rulebook that doesn't pass the rule checks gives
    no rules and its problems (needs review, never a row). There is no live validation to fall back on."""
    refuse_state_alone(jurisdiction)
    p = place_of(_folder(jurisdiction))
    out = []
    memo = {}       # each file hashed and each folder listed once for all these laws' certificates (published._read)
    for folder, book in p.inherited_rulebooks():
        law = {"key": f"{folder.parent.name}/{folder.name}", "title": _title(folder), "folder": folder,
               "rulebook": book, "rules": [], "problems": [], "section_of": None, "documents": {},
               "not_checked_yet": [], "coverage_problem": None, "kinds": {}, "unpublished": False, "revalidation": None,
               **_scope_settings(folder)}
        law["short"] = law["title"].split(" (")[0]
        if book is None:
            law["problems"] = [NO_RULES.format(folder=law["key"])]
        else:
            got = frozen(folder, book, memo=memo)
            again = revalidation.status(folder, book, got["problems"], got.get("hashes"))
            if again and again.get("state") == revalidation.RUNNING and not got["problems"]:
                # just published by this worker, not yet checked against the files: not used yet
                got = {"problems": list(again["why"]), "documents": {}, "kinds": {}, "book": None}
            if again and again.get("state") == revalidation.CHANGED and not got["problems"]:
                # current, but Gordium's files changed since this worker started: its rules aren't used either
                lead = {revalidation.UNREADABLE_WORDS: "Gordium couldn't read its own files since this worker started",
                        revalidation.STOPPED_WORDS: "Since this worker started"}.get(
                    revalidation.restart_words(again["why"]), "Gordium's files changed on disk since this worker started")
                got = {"problems": [f"{lead}: {_few(again['why'])}"],
                       "documents": {}, "kinds": {}, "book": None}
            law.update(problems=got["problems"], documents=got["documents"], kinds=got["kinds"],
                       unpublished=bool(got["problems"]), revalidation=again)
            if not law["problems"]:
                try:      # never a crash (zoning's answer goes with it); the very bytes the certificate's sha256 is of
                    law["rules"] = joined_rulebook(book, got["book"])["rules"]
                    law["section_of"] = _sections(folder)
                except Exception as e:
                    law["problems"], law["rules"], law["section_of"] = [_unreadable(e)], [], None
        law["not_checked_yet"], law["coverage_problem"] = _not_checked_yet(folder, law["rules"])
        out.append(law)
    # "folder": where the place's use words are (code_scope reads their names): its own, or for a place with no zoning
    # rulebook the place its settings name (rule_format/place.py uses_folder)
    return {"place": p.name, "folder": p.uses_folder, "jurisdiction": p.jurisdiction, "laws": out}


def _not_checked_yet(folder: Path, rules: list) -> tuple[list[dict], str | None]:
    """([{section, name, label, file}] the law's pieces labeled rule or flag that have no rules in the rules loaded:
    the rule pieces first, in the order section_names.yaml gives, then the book's; then the flag pieces, in the
    book's order], the problem reading the list or None). Read from the generated coverage list, never from code. A piece
    it says has rules counts as not checked unless every one of those rules is among `rules` (a rulebook refused, or
    a list older than the rulebook, never makes a section look checked), and so does every piece its own
    `not_checked_yet` names (the two never disagree in a generated list; if they do, the more cautious stands)."""
    loaded = {r.get("id") for r in rules if isinstance(r, dict)}
    files = sorted(folder.glob(COVERAGE))
    if not files:
        return [], f"no {COVERAGE} in {folder.name}"
    missing = []
    try:
        for path in files:
            data = load(path)
            where = f"{folder.name}/{path.relative_to(folder).as_posix()}"
            listed = [str(p) for p in data.get("not_checked_yet") or []]
            for pid, entry in data["pieces"].items():
                ids = entry["rules"]
                if not ids or not set(ids) <= loaded or str(pid) in listed:
                    missing.append({"section": str(pid), "heading": str(entry.get("heading") or pid),
                                    "label": "flag" if entry.get("label") == "flag" else "rule", "file": where})
            seen = {m["section"] for m in missing}
            missing += [{"section": p, "heading": p, "label": "rule", "file": where} for p in listed if p not in seen]
    except Exception as e:          # a list that can't be read is needs review, never "everything is checked"
        return [], f"{path.name} can't be read ({type(e).__name__}: {e})"
    try:
        names = (load(folder / NAMES) or {}).get("names") or {} if (folder / NAMES).is_file() else {}
        names = names if isinstance(names, dict) else {}
    except Exception:               # wording only: the law's own headings stand in
        names = {}
    order = {pid: n for n, pid in enumerate(names)}
    # the rule pieces in section_names.yaml's order, then the book's; the flag pieces after them, in the book's order
    missing.sort(key=lambda m: (1, 0) if m["label"] == "flag" else (0, order.get(m["section"], len(order))))
    return [{**m, "name": names[m["section"]] if isinstance(names.get(m["section"]), str) and
             names[m["section"]].strip() else m["heading"]} for m in missing], None


def _scope_settings(folder: Path) -> dict:
    """state.yaml's `scope` (which buildings the law covers: code_scope.CODES, or None for every building) and its
    `waiting_why` (what its waiting row says; None: WAITING_WHY, the house code's words). Read as words only; a
    state.yaml that can't be read gives neither (its problem is said by state_settings_problems)."""
    try:
        s = load(folder / STATE_SETTINGS)
    except Exception:
        s = None
    s = s if isinstance(s, dict) else {}
    scope = s.get("scope") if s.get("scope") in code_scope.CODES else None
    why = s.get("waiting_why") if isinstance(s.get("waiting_why"), str) and s["waiting_why"].strip() else None
    # `runs_for`: a law run only for stated work on an existing building (existing_work.runs: the EBCNYS's)
    runs_for = s.get("runs_for") if s.get("runs_for") == existing_work.RUNS_FOR else None
    # `complies_words`: what the law's not-checked-yet line says Gordium never calls compliant while a section is left
    # (NOT_YET_WHY; left out: the results title's first word, "egress"): the Building Code's sections go past egress
    complies = s.get("complies_words") if isinstance(s.get("complies_words"), str) and s["complies_words"].strip() else None
    return {"scope": scope, "waiting_why": " ".join(why.split()) if why else None, "runs_for": runs_for,
            "complies_words": complies.strip() if complies else None}


def _title(folder: Path) -> str:
    """How the law's results are headed: state.yaml's results_title, else "<name> building code"; a state.yaml that
    can't be read gives the folder's name (its problem is said by state_settings_problems, never a crash)."""
    try:
        s = load(folder / STATE_SETTINGS)
    except Exception:
        s = None
    s = s if isinstance(s, dict) else {}
    words = lambda v: v.strip() if isinstance(v, str) and v.strip() else None
    return words(s.get("results_title")) or f"{words(s.get('name')) or folder.name.replace('_', ' ')} building code"


def _sections(folder: Path):
    """section(file, page, line): the code section a cited line is in ("R319.2.3"), from the state's sections
    files; "" for a line in none. A line of a law this one cites (state.yaml `cites`) is named with its book's short
    name first ("BCNYS 1020.5"), so an architect never reads another book's section as this one's."""
    spans = {}
    for top, short in [(folder, "")] + [(c, None) for _, c in cited_folders(folder)]:
        # each book of the folder's own sources.yaml, by its own sections file, as rulebook._load_documents reads it:
        # never a stray copy of another law's (review round 3), never a name the certificate leaves out (a hidden
        # ".x.sections.jsonl" it counts: the compile of the law whose folder holds it refuses that law,
        # rulebook.hidden_file_problems, a cited law's included)
        for name in _documents(top):
            path = top / "2_extracted_text" / f"{Path(name).stem}.sections.jsonl"
            if name in spans or generated_name(path.name) or not path.is_file():
                continue                         # a file name two laws share is never cited (rulebook._load_cited)
            header, pieces = load_pieces(path)
            if header.get("file") != name:
                continue
            first = short if short is not None else _book_short(top, header["file"]) + " "
            spans[header["file"]] = [(pg, a, b, first + pid.partition(":")[0]) for pid, piece in pieces.items()
                                     for pg, a, b in piece["lines"]]

    def section(file, page, line):
        return next((pid for pg, a, b, pid in spans.get(file, ()) if pg == page and a <= line <= b), "")
    return section


def _documents(folder: Path) -> list[str]:
    """The file names a law folder's sources.yaml lists, in its order ([] where it can't be read)."""
    try:
        return [d["file"] for d in load(folder / "1_source_documents/sources.yaml")["documents"]
                if isinstance(d, dict) and isinstance(d.get("file"), str)]
    except Exception:
        return []


def _book_short(folder: Path, file: str) -> str:
    """A book's short name, the letters its sources.yaml title ends with in brackets ("2025 Building Code of New York
    State (BCNYS)": BCNYS), else its file name: never its law's results heading ("Egress (...)")."""
    try:
        entry = next((d for d in load(folder / "1_source_documents/sources.yaml")["documents"]
                      if isinstance(d, dict) and d.get("file") == file), {})
    except Exception:
        entry = {}
    found = re.search(r"\(([A-Z][A-Za-z]*)\)\s*$", str(entry.get("title") or ""))
    return found.group(1) if found else file


def _no_rooms(interior) -> bool:
    """No interior read yet: none given, or a readable description whose list of rooms is empty (massing). A
    description that leaves `rooms` out isn't waiting: the measuring says the rooms weren't read (needs review)."""
    if interior is None:
        return True
    return isinstance(interior, dict) and interior.get("format") == INTERIOR_FORMAT and interior.get("rooms") == []


def check(found: dict, interior, values: dict, allowed: dict, ground: dict | None = None,
          chosen: set | None = None) -> dict:
    """Every inherited law's rows and items for one design. `interior`: the interior description
    (gordium.interior/1, docs/interior/interior_description_format.md), or None when none is drawn. `values`: the
    building's measures (dwelling units…), `allowed`: the place's allowed values (its uses), `ground`: the ground the
    architect stated (model_measurement.routes.story_place.ground_of; None: none), for where each story sits against
    the grade plane.

    Where the place inherits laws that each cover some buildings (state.yaml `scope`: New York's Residential Code and
    Building Code), code_scope.decide picks the one that covers this building from `values` and the description's
    `building` block, and only that one runs: a house the Residential Code covers is checked exactly as before. Where
    it can't tell (a fact missing, or both possible), each runs with a needs-review line saying why, first in its
    section, so neither reads as the answer (principle 4). The decision is the result's `code_scope`.

    `chosen`: the keys of the code books the architect chose in Setup (design_checker/code_books.py), or None for every
    one. A law that would run here but wasn't chosen isn't run: its section and its one item say it wasn't checked
    (code_books.left_out_item), never a row of its rules and never a pass; a law that wouldn't run anyway (a book for
    another kind of building) says nothing more. `ran`: {law key: True} for each law run."""
    waiting = _no_rooms(interior)
    building = interior.get("building") if isinstance(interior, dict) else None
    # the place's own uses as they are (an empty set: it lists none, so every use needs review) and its own names
    scope = code_scope.decide(values, building, (allowed or {}).get("use"), found.get("folder"), interior) if any(
        law.get("scope") for law in found["laws"]) else None
    would = [law for law in found["laws"]
             if (scope is None or law.get("scope") is None or scope["code"] in (None, law["scope"]))
             and existing_work.runs(law, building, values, scope)]
    run = [law for law in would if chosen is None or law["key"] in chosen]
    undecided = scope is not None and scope["code"] is None
    # stated groups contradicted (GOD-259): by the rooms' unit marks (code_scope.units_contradiction: decide holds on
    # it whatever else held it, the Residential Code aside, which reads no group), or by the stated use or units
    # (code_scope.GROUP_CONFLICTS: what held the decision). No law's rules read them then, so every row resting on them needs review, a fail as much as a
    # pass (the true group isn't known: principle 4); the facts as stated still say what is stated (Setup never asks
    # for groups already given). `held`: (why, what settles it), or None
    held = (scope["why"], scope["ask"]) if scope is not None and scope["code"] is None and \
        scope.get("ask_headline") in code_scope.GROUP_CONFLICTS else None
    if held:
        groups = code_scope._given({**{k: v for k, v in (values or {}).items() if k in code_scope.FACTS},
                                    **(building if isinstance(building, dict) else {})})[0].get("occupancy_groups")
        law_building, law_given = _without_groups(building, groups), _without_groups(values, groups)
    else:
        law_building, law_given = building, values
    # and the description as the laws read it: its building block without them, for every reader of the block (the
    # routes' facts, the occupant loads, the escape openings' links), the fingerprint still the description's own
    law_interior = {**interior, "building": law_building} if held and isinstance(building, dict) else interior
    # the groups read though stated facts disagree with them, on the architect's confirmation (GOD-264,
    # code_scope.decide): every row reading them cites it, and so does the Existing Building Code's own line
    sure = scope.get("confirmed") if scope is not None else None
    if sure:
        sure = {**sure, "reads": _measures_from_groups(values, building, interior, sure["groups"])}
    sections, items, rows, results, ids, readings = [], [], [], {}, set(), {}
    for law in would:                   # chosen out in Setup: one item and its section, never a row of its rules
        if law not in run:
            from design_checker import code_books
            book = code_books.title_of(found, law)
            items.append(code_books.left_out_item(law, book))
            ids.add(items[-1]["id"])
            sections.append({"key": law["key"], "title": law["title"], "state": present.NOT_CHECKED,
                             "summary": code_books.LEFT_OUT_SHORT, "rules": len(law["rules"]),
                             "rulebook": _shown(law["rulebook"]), "problems": []})
    routes_memo = {}                    # the routes measured once per check for every law asking the same (_routes_once)
    settle = None                       # the Setup facts that can still settle a row (setup_facts.py), or None: all
    settle_sets = None                  # each of them with the check sets (topics) of the rows it can settle
    settle_rules = None                 # each of them with the rules it can settle (their ids; setup_facts.ANY: any)
    for law in run:
        measured = None if waiting else _measured(law, law_interior, readings, ground, law_given, routes_memo, scope)
        law_values, law_allowed = _law_values(law, law_given, allowed, law_building, law_interior, measured,
                                              found.get("folder"))
        # rules that can't be used are said whether or not rooms are drawn: never hidden behind "waiting"
        # the facts stated as the law reads them: a level set aside unread (existing_work.without_level, GOD-81) is no
        # answer, so its rows still ask and Setup's counts are those with no level (review round 1 of #616, finding A)
        seen, seen_values = existing_work.without_level(building, values) if law.get("runs_for") else (building, values)
        block = {**{k: seen_values[k] for k in code_scope.FACTS if k in seen_values},
                 **(seen if isinstance(seen, dict) else {})}
        stated = {k for k, v in block.items() if k in code_scope.FACTS and v is not None}   # stated, or unreadable
        first_row = len(rows)                 # this law's rows start here (rows gathers every law's)
        mine = _law_items(law, measured, law_values, law_allowed, rows, results, stated) \
            if not waiting or law["problems"]             else [_waiting_item(law)]
        if not waiting and not law["problems"]:   # rules refused: none was used (BAD_RULES says so); waiting stays
            mine += _not_yet_items(law)           # waiting, its row lists them (_waiting_item)
        if not waiting and not law["problems"]:   # work on an existing building: the Building Code's answers guarded
            by_id = {r["id"]: r for r in law["rules"] if isinstance(r, dict) and isinstance(r.get("id"), str)}
            mine = existing_work.apply(law, mine, rows, results, law_building,
                                       lambda i, n, s, r, law=law: _own_item(law, i, n, s, r), law_given, law_interior,
                                       lambda i, law=law, by_id=by_id: _decorated(i, law, by_id.get(i["rule"])),
                                       parts=(measured or {}).get("parts"), held=held is not None,
                                       confirmed=bool(sure))
        if scope is not None and law.get("scope"):
            mine += _scope_items(law, scope)
        elif held and law.get("runs_for"):
            mine.append(_own_item(law, f"{law['short'].lower()}.{UNITS_HELD_ID}", UNITS_HELD_NAME, present.REVIEW,
                                  UNITS_HELD_WHY.format(why=held[0], ask=held[1])))
        elif sure and law.get("runs_for"):      # the groups read on the architect's confirmation: said, as the hold is
            mine.append(_own_item(law, f"{law['short'].lower()}.{UNITS_CONFIRMED_ID}", UNITS_CONFIRMED_NAME,
                                  present.NOT_APPLICABLE, sure["words"]))
        if sure:                                # and on every row whose rule reads them
            mine = _cite_confirmation(mine, law, sure, rows[first_row:])   # this law's rows only: one rule id
                                                                            # can be in two laws (review, d304a94ea)
        if law.get("runs_for") and not waiting:   # the stated alteration level against the work area drawn
            mine += existing_work.level_items(law, building, interior,
                                              lambda i, n, s, r, law=law: _own_item(law, i, n, s, r), values)
        if (law.get("scope") == code_scope.BUILDING or law.get("runs_for")) and not waiting and not law["problems"]:
            decide = (lambda facts: code_scope.decide(values, facts, (allowed or {}).get("use"),
                                                      found.get("folder"), interior)["code"]) if scope is not None else None
            detail = setup_facts.settling_detail(law, measured, law_values, law_allowed, block, interior, decide)
            where = {f: d["alone"] | set(d["together"]) | ({setup_facts.ANY} if d["any"] else set())
                     for f, d in detail.items()}
            settle = (settle or set()) | set(where)
            settle_sets = _fact_sets(law, where, settle_sets)
            settle_rules = settle_rules or {}
            for fact, d in detail.items():
                mine_ = settle_rules.setdefault(fact, {"alone": set(), "together": {}, "any": False})
                mine_["alone"] |= d["alone"]
                mine_["any"] = mine_["any"] or d["any"]
                for rule, others in d["together"].items():
                    mine_["together"].setdefault(rule, set()).update(others)
        mine.sort(key=lambda i: ORDER[i["status"]])          # what fails first, then needs review (stable)
        for i in mine:                                       # one id per item, across laws too (hosts refuse twins)
            if i["id"] in ids:
                i["id"] = f"{i['id']}#{law['key']}"
            ids.add(i["id"])
        items += mine
        calm = waiting and not law["problems"] and not undecided    # a law only waiting for rooms
        sections.append({"key": law["key"], "title": law["title"],
                         "state": WAITING if calm else present.state(mine),
                         "summary": WAITING_WORDS if calm else present._law_summary(mine),
                         "rules": len(law["rules"]), "rulebook": _shown(law["rulebook"]),
                         "problems": list(law["problems"])})
    measured = next(iter(readings.values()), None)
    dropped = dropped_laws(run)
    return {"sections": sections, "items": items, "rows": rows, "results": results, "waiting": waiting,
            # each law run here whose rules couldn't be used, with why (recorders.py: no recorder writes an answer
            # while it isn't empty); only where one was, so an answer with every law used is as it was
            **({recorders.DROPPED: dropped} if dropped else {}),
            "interior": None if measured is None else {k: measured[k] for k in ("parts", "problems", "not_checked",
                                                                                "has_none")},
            "interior_sha256": fingerprint(interior), **({"code_scope": scope} if scope is not None else {}),
            "ran": {law["key"]: True for law in run},
            # the Building Code's facts a Setup answer can still settle a row with (words only: what the form asks)
            "setup_facts": None if settle is None else sorted(settle),
            # the rooms whose use the routes read from their function (model_measurement/routes/room_use.py), for the
            # pane's one confirm (Revit: Gordium: Use written as shown); only where the routes measured them
            "room_use_readings": room_use.listed(outdoor.indoors(interior)[0]) if any(
                k.startswith(ROUTES) for k in readings) and isinstance(interior, dict) else [],
            # each Setup fact's topics: the check sets of the rows it can settle, or "all" (words only: the pane asks
            # a fact under its topics, docs/decisions/2026-12-04_check_first_topics.md; never part of a verdict)
            "setup_fact_sets": None if settle_sets is None else {f: sorted(s) for f, s in sorted(settle_sets.items())},
            # the building facts nothing here reads, said only where the Residential Code alone would run (words only:
            # the Revit form leaves those of its building checklist out; None, or an older worker: every one shown)
            "setup_facts_unread": _facts_unread(would, scope, values, building, allowed, found.get("folder"), interior),
            # a floor of rooms that may stand below the ground (has_none.below_entrance): the Revit checklist then
            # shows its Basements line as the model shows one, never stated none by "None of the others" (Revit eval
            # 2026-12-15, U2); and each "has none" claim the measuring refuses, with why, for the pane to say beside the
            # tick ("stated, but not used"). Words only: the rows read the claims as the measuring takes them
            **({"basement_shown": shown} if isinstance(interior, dict)
               and (shown := has_none.below_entrance(interior)) else {}),
            # said of the building checked, as the Setup form says it ("the model says the building has no
            # basements" on an apartment building; GOD-164)
            **({"has_none_not_used": {k: of_building(v, building_noun(values.get("use")))
                                      for k, v in refused.items()}}
               if isinstance(interior, dict) and (refused := has_none.not_taken(interior)) else {}),
            # what the model shows none of, where nothing is claimed (none_readings.py; GOD-97): readings the Revit
            # checklist offers beside each tick, stated only by the architect's click. Words only: no row reads them
            **({"none_readings": offered} if isinstance(interior, dict)
               and (offered := none_readings.readings(interior)) else {}),
            # how each Setup fact settles rules (setup_facts.settling_detail; eval 2026-12-15, C6): the Revit Setup
            # form asks the building checklist's biggest first (plan A3) by the rules an answer settles on its own;
            # words only: an order, never part of a verdict (_fact_rules)
            **_fact_rules(settle_rules)}


def _few(words: list) -> str:
    """The first three of a list, then how many more."""
    return "; ".join(str(w) for w in words[:3]) + (f" (and {len(words) - 3} more)" if len(words) > 3 else "")


def dropped_laws(run: list) -> list[dict]:
    """[{law: its key, title, why: [each reason], certificate: True where its frozen copy (published.frozen) was the
    reason}] for each law run whose rules weren't used (a certificate missing or stale, no rulebook, a rulebook that
    can't be read): its answer is one needs-review item saying so, never a pass, but an answer short of a whole law,
    which no recorder may keep as if it were the checker's whole answer (GOD-185)."""
    return [{"law": law["key"], "title": law["title"], "why": list(law["problems"]),
             "certificate": bool(law.get("unpublished")),
             # the worker's re-validation of it, where one runs: "running" or "failed" (rule_format/revalidation.py)
             **({"revalidation": law["revalidation"]["state"]} if law.get("revalidation") else {})}
            for law in run if law["problems"]]


def _fact_rules(kept: dict | None) -> dict:
    """The answer's three parts saying how each Setup fact settles rules (setup_facts.settling_detail across the laws
    run), each None where no Building Code law said:
    `setup_fact_rules`: {fact: the rules its answer settles on its own (other blank facts left blank), 0 or more},
    for each fact but those moving the whole check;
    `setup_fact_rules_with`: {fact: {"rules": how many more it settles only beside other answers, "with": the other
    facts those rules read, the most shared first}}, where any;
    `setup_fact_whole`: the facts whose answer moves the governing code, an occupant load or the routes' own measuring
    (any rule may move: never a number, as every rule of the laws run would say far more than ever moves: the eval
    saw Assembly spaces said 907 rules where answering all 25 lines moved 200);
    `setup_fact_rules_same`: {fact: the other facts whose answer alone settles exactly the same rules, sorted}, where
    any (T10: two lines each said "settles 62 rules" where it is one set of 62, read as 124; the form says "the same 62
    rules as ..." instead)."""
    if kept is None:
        return {"setup_fact_rules": None, "setup_fact_rules_with": None, "setup_fact_whole": None,
                "setup_fact_rules_same": None}
    alone, with_, whole = {}, {}, []
    for fact, d in sorted(kept.items()):
        if d["any"]:
            whole.append(fact)
            continue
        alone[fact] = len(d["alone"])
        more = {r: o for r, o in d["together"].items() if r not in d["alone"]}
        if more:
            shared = {}
            for others in more.values():
                for o in others:
                    shared[o] = shared.get(o, 0) + 1
            with_[fact] = {"rules": len(more), "with": sorted(shared, key=lambda o: (-shared[o], o))}
    return {"setup_fact_rules": alone, "setup_fact_rules_with": with_, "setup_fact_whole": whole,
            "setup_fact_rules_same": _same_rules(kept) or None}


def _same_rules(kept: dict) -> dict:
    """{fact: the other facts whose "alone" rules are exactly its own (a set of one or more), sorted}, only facts
    sharing one: two answers that each settle the same rules settle them once, never twice as many."""
    by_set = {}
    for fact, d in kept.items():
        if not d["any"] and d["alone"]:
            by_set.setdefault(frozenset(d["alone"]), []).append(fact)
    return {f: sorted(o for o in facts if o != f)
            for facts in by_set.values() if len(facts) > 1 for f in sorted(facts)}


def _facts_unread(would: list, scope: dict | None, values: dict, building, allowed: dict, folder, interior) -> list | None:
    """The yes/no building facts (code_scope.FACTS) no rule of a law that would run here reads and no answer to which
    moves the code choice off the Residential Code, where the code choice says the Residential Code and every law that
    would run is the Residential Code's (Revit eval 2026-12-15: a house's Setup listed every Building Code feature
    fact, though none can settle a row of the Residential Code). Each fact is tried both ways in code_scope.decide,
    as setup_facts tries one against the code choice. A fact stated, a core fact (setup_facts.CORE), and every fact
    where the Building Code, a law run for existing work, or a law no code choice scopes would run (each may read
    them; setup_facts says which settle there): never listed. None: nothing is said (every fact shown). Words only:
    never read as answered."""
    if scope is None or scope.get("code") != code_scope.RESIDENTIAL or not would:
        return None
    if any(law.get("scope") != code_scope.RESIDENTIAL or law.get("runs_for") for law in would):
        return None
    read = set()
    for law in would:
        for _rule, _text, names in setup_facts._formulas(law.get("rules")):
            read |= names
    block = building if isinstance(building, dict) else {}
    unread = []
    for fact, kind in code_scope.FACTS.items():
        if kind not in ("yes_no", "smokeproof") or fact in read or fact in setup_facts.CORE or block.get(fact) is not None:
            continue
        if any(code_scope.decide(values, {**block, fact: answer}, (allowed or {}).get("use"), folder,
                                 interior)["code"] != code_scope.RESIDENTIAL for answer in (True, False)):
            continue                                  # it can move the code choice: the Building Code may then read it
        unread.append(fact)
    return sorted(unread)


ALL_SETS = "all"          # a fact whose answer can move rows of any topic (setup_facts.ANY), or one not placed


def _fact_sets(law: dict, where: dict, kept: dict | None) -> dict:
    """{fact: {check set key, ...}}: setup_facts.settling_where's rules placed in their check sets, as the pane places
    each row (rule_format.check_sets: a state law's rule by where its first quote is in its book), added to `kept`
    (the facts of laws before). A rule nothing places, a fact moving every rule (setup_facts.ANY), or sets that can't be
    read at all give ALL_SETS: such a fact is asked whatever topics are on (never hidden for want of a set)."""
    from rule_format import check_sets
    out = {f: set(s) for f, s in (kept or {}).items()}
    by_id = {r.get("id"): r for r in law.get("rules") or [] if isinstance(r, dict)}
    try:
        data = check_sets.mapping()
        locator = check_sets.Locator.kept(law["folder"])
    except Exception:                    # sets can't be read: every fact under every topic
        data = locator = None
    for fact, rules in where.items():
        mine = out.setdefault(fact, set())
        for rule in rules:
            got = None
            if data is not None and rule != setup_facts.ANY and isinstance(by_id.get(rule), dict):
                try:
                    got = check_sets.set_of(by_id[rule], False, locator, data)
                except Exception:
                    got = None
            mine.add(got or ALL_SETS)
    return out


def which_code(got: dict) -> dict | None:
    """The code decision as a host shows it at the top of the results (Ben, 2026-11-22: chosen for the architect,
    shown, never a choice offered): {code, title, why, cites: [{section, document, page, quote}], ask, assumes:
    [words]}, the very words of code_scope.decide; None where the place's laws don't split buildings between books."""
    scope = got.get("code_scope")
    return None if scope is None else {**{k: scope[k] for k in ("code", "title", "why", "cites", "ask", "assumes")},
                                       **{k: scope[k] for k in ("ask_headline", "confirmed") if scope.get(k)}}


ROUTES = "routes"
ROUTES_AND_INTERIOR = "routes and the interior's stairs and guards"
SCOPE_ID = "code_scope"
SCOPE_OPEN_NAME = "Which code governs this building: can't tell yet"
SCOPE_OPEN_WHY = ("Gordium can't tell whether the Residential Code or the Building Code of New York State covers this "
                  "building: {why} ({cites}). To settle it, {ask}. Both are shown; neither is the answer until then")
SCOPE_NAME = "This building is under the {book}"
# the stated occupancy groups set aside where the rooms' unit marks or the stated use or units contradict them (check,
# GOD-259): the Existing Building Code's own line (the Building Code's and the Residential Code's say it in their code
# decision line)
UNITS_HELD_ID = "groups_contradicted"
UNITS_CONFIRMED_ID = "groups_confirmed"
UNITS_CONFIRMED_NAME = existing_work.CONFIRMED_LINE   # "The occupancy groups are read as stated, as confirmed"
# a row whose rule reads the groups, the groups confirmed as stated (_cite_confirmation)
CONFIRMED_ROW = "It reads the occupancy groups as stated ({groups}), as {by} confirmed on {at} ({mark})."
# the measures worked out from the groups (code_scope.DERIVED), and the groups themselves
GROUP_MEASURES = frozenset({"occupancy_groups"} | {m for m, (fact, _) in code_scope.DERIVED.items()
                                                    if fact == "occupancy_groups"})
UNITS_HELD_NAME = existing_work.HELD_LINE   # "The occupancy groups disagree with what else is stated"
UNITS_HELD_WHY = ("Gordium doesn't read the stated occupancy groups: {why}. So every rule resting on the groups needs "
                  "review. To settle it, {ask}")
SCOPE_WHY = "The {book} covers this building: {why} ({cites})"


OCCUPANT_LOAD_FACTORS = "5_building_code_rules/drafted/records/occupant_load_factors.yaml"   # Table 1004.5, frozen


# the interior measuring's part kinds the Building Code also reads (section group 7: stairs 1011, handrails 1014,
# guards 1015, for every occupancy), measured as the house code's are, from the description's own `stairs` and
# `guards`: never its rooms, openings or exit door, which are the house code's (a commercial story's rooms aren't
# sleeping rooms to check)
BUILDING_INTERIOR_KINDS = ("stair", "guard")
# the part kinds a rule may name that these give (open_side: a guard stands in, each_part.STAND_INS; a stair's
# handrail is within it): a Building Code law with a rule over any of them has its stairs and guards measured
READS_INTERIOR = ("stair", "guard", "open_side", "handrail", "ramp")


def _reads_interior(law: dict) -> bool:
    """Whether any of the law's rules repeats over, or sits within, a kind the interior measuring gives
    (READS_INTERIOR): only then are its stairs and guards measured, so a check whose rules read none of them says
    nothing about stairs it doesn't check."""
    return any(isinstance(r, dict) and (r.get("for_each") in READS_INTERIOR or r.get("within") in READS_INTERIOR)
               for r in law.get("rules") or [])


def _stated_stories(interior, values: dict | None):
    """(the most stories the check gives the building, in whose words) or None: "no stairs" beside two or more is a
    contradiction (model_measurement.interior._stairs_against_floors). Each count where it is a number: the
    architect's count above grade plane (the check's values, or the description's `building` block), the count the
    architect typed for the place (code_scope.STORIES_TYPED, check.py: kept even where the place's count is an open
    question) and the place's own count (Ithaca's `stories`, as drawn or typed)."""
    block = interior.get("building") if isinstance(interior, dict) else None
    values = values if isinstance(values, dict) else {}
    above = "the architect states {n} stories above grade plane"
    given = [(values.get("stories_above_grade_plane"), above),
             (block.get("stories_above_grade_plane") if isinstance(block, dict) else None, above),
             (values.get(code_scope.STORIES_TYPED), "the architect gives the building {n} stories"),
             (values.get("stories"), "the building's stories, as the place counts them (drawn or typed), are {n}")]
    counts = [(v, words) for v, words in given          # a whole number of any size is a count (never a crash)
              if type(v) is int or type(v) is float and math.isfinite(v)]
    return max(counts, key=lambda c: c[0]) if counts else None



def _routes_stories(interior, values: dict | None):
    """_stated_stories, and the most stories the drawing allows where Ithaca's count is an open question
    (code_scope.STORIES_AT_MOST, check.py): the routes' story facts never take "no stairs" beside a building that may
    have two or more (the story facts' merge review of #279). A count the check gives that can't be read (text, not
    a finite number) may be two: so it is taken."""
    values = values if isinstance(values, dict) else {}
    keys = ("stories_above_grade_plane", code_scope.STORIES_TYPED, "stories", code_scope.STORIES_AT_MOST)
    number = lambda v: type(v) is int or type(v) is float and math.isfinite(v)
    if any(values.get(k) is not None and not number(values.get(k)) for k in keys):
        return 2, "a story count the check gives can't be read, so the building may have {n} stories"
    stated = _stated_stories(interior, values)
    most = values.get(code_scope.STORIES_AT_MOST)
    if number(most) and (stated is None or most > stated[0]):
        return most, "the building may have {n} stories, as the place counts them"
    return stated


def no_stairs_refused(interior, values: dict | None = None, ground: dict | None = None) -> str | None:
    """Why the egress check doesn't take the model's "no stairs" (`stairs: []`), or None where it does: wherever either
    of its readings refuses it, each by its own function, so Setup's "what the model shows" (model_shows), which reads
    the claim through this, never drifts from them (#603, Ben's decision 2026-12-22):
    - the routes' (model_measurement.routes.no_stairs_refused, as _stair_points reads it, with _routes_stories and the
      ground the architect stated, story_place.ground_of: levels listed, a block count that can't be read, floors a
      story from the ground);
    - the stair measuring's (model_measurement.interior._stairs_against_floors with _stated_stories). The Building
      Code's landing bounds (BUILDING_LANDING, 1/2 in either way) lie within the house code's (8 1/4 in below, 1 1/2 in
      above), so its refusal covers the house measuring's too."""
    from model_measurement.interior.read import Reader
    from model_measurement.routes import no_stairs_refused as routes_refuse
    return routes_refuse(interior, _routes_stories(interior, values), ground) or \
        interior_landing._stairs_against_floors(interior, Reader(interior.get("units")),
                                                _stated_stories(interior, values),
                                                landing=interior_landing.BUILDING_LANDING)


def _stairs_and_guards(interior, stated_stories=None) -> dict:
    """The interior measuring of the description's stairs and guards alone (BUILDING_INTERIOR_KINDS): the measuring
    run on the description with its rooms, openings and doors given as none and no `has_none` (a house's claims), so
    its only parts and problems are the stairs' and guards' own. A kind the description doesn't give is not read
    (None, with the measuring's problem saying so): its rules need review, never pass. A description that isn't a
    mapping is measured as it is (its problem said)."""
    whole = interior                          # "no stairs" is read against the whole description's floors
    if isinstance(interior, dict):
        keep = {k: interior[k] for k in ("format", "units", "stairs", "stairs_found", "stairs_not_complete", "guards")
                if k in interior}
        interior = {**keep, "rooms": [], "openings": [], "doors": []}
    got = measure_interior(interior, whole=whole, stated_stories=stated_stories,
                           landing=interior_landing.BUILDING_LANDING)   # BCNYS 1010.1.4 and 1010.1.6
    return {"parts": {k: got["parts"].get(k) for k in BUILDING_INTERIOR_KINDS}, "problems": got["problems"],
            "refused": got.get("refused") or {}}


# the interior measuring's sleeping rooms and escape openings the Building Code reads (section group 8a: 1031,
# emergency escape and rescue openings), from the description's own rooms and openings alone, no house claims (but
# the building's stated no-basement claim, which decides which blank escape marks are moot: _moot_claims, GOD-94)
BUILDING_ESCAPE_KINDS = ("sleeping_room", "emergency_escape_opening")
# and every window of the openings (section group 7f: 1015.8, window openings), measured on its own
# (model_measurement/interior/windows.py), read with them
READS_ESCAPE = ("sleeping_room", "emergency_escape_opening", "basement", "window")
ESCAPE = "escape openings"


def _reads_escape(law: dict) -> bool:
    """Whether any of the law's rules repeats over, or sits within, a kind of READS_ESCAPE."""
    return any(isinstance(r, dict) and (r.get("for_each") in READS_ESCAPE or r.get("within") in READS_ESCAPE)
               for r in law.get("rules") or [])


def _escape_openings(interior, stated_stories=None) -> dict:
    """The interior measuring of the description's rooms and escape openings alone (BUILDING_ESCAPE_KINDS): run on
    the description with its doors given as none, its stairs and guards left out, and no `has_none` (a house's
    claims, never a building's: none makes a part; only the whole description's stated no-basement claim decides
    which blank escape marks are moot, _moot_claims, GOD-94), so its only parts and problems are the sleeping rooms'
    and openings' own (the
    measuring's "weren't read" for the stairs and guards left out is dropped: _stairs_and_guards reads those). Never
    "stairs: []" forced in: an empty list of stairs says the building has none, which the measuring checks against
    its floors (#279), a needs-review line about stairs this reading never gives. A sleeping room is only a room
    stated `sleeping: true` (or an enclosed space with no room drawn in it, a `maybe` whose every row needs review):
    never a room said not to be one. Unless the description says its openings are all of them, one more escape opening
    stands for those it may leave out (model_measurement.interior.openings_left_out, GOD-214)."""
    left_out = ()
    whole = interior                                  # the windows read its stairs and openings_complete too
    if isinstance(interior, dict):
        # its levels too: a story listed with nothing read on it may hold a sleeping room (interior._unread_stories)
        keep = {k: interior[k] for k in ("format", "units", "rooms", "openings", "unknown_spaces", "levels",
                                         "all_levels", "rooms_not_read")
                if k in interior}
        interior = {**keep, "doors": []}
        left_out = tuple(InteriorStop("not_read", what=k, key=k).reason for k in ("stairs", "guards"))
    # the whole description too: a door's two sides (its `sides`, `between_rooms`) say where its escape mark is moot
    # (interior/moot.py); its stairs aren't given here, so it is never read against the floors
    got = measure_interior(interior, whole=whole, moot_claims=_moot_claims(whole), moot_none_of=moot.NONE_OF_BUILDING)
    got["problems"] = [p for p in got["problems"] if p not in left_out]
    parts = {k: got["parts"].get(k) for k in BUILDING_ESCAPE_KINDS}
    # a sleeping room is also a routes' space, and an opening's id may be a door's: each takes its kind into its id
    # (a part id is one part across every kind, rule_format.parts), its description id kept in `more`
    for kind, words in (("sleeping_room", "sleeping room"), ("emergency_escape_opening", "escape opening")):
        for part in parts[kind] or []:
            if isinstance(part, dict) and isinstance(part.get("id"), str):
                part.setdefault("more", {})["described_id"] = part["id"]
                part["id"] = f"{part['id']} ({words})"
                if isinstance(part.get("within"), str):
                    part["within"] = f"{part['within']} (sleeping room)"
    # the escape openings the model may leave out, unless it states its openings are all (GOD-214, as the windows'
    # below): one row of every 1031 rule over escape openings, so none passes on the openings sent alone
    if isinstance(parts["emergency_escape_opening"], list) and (stand_in := openings_left_out(whole)) is not None:
        parts["emergency_escape_opening"].append(stand_in)
    windows = measure_windows(whole, stated_stories)        # 1015.8: every window, its own kind (review round 4)
    for part in windows["parts"] or []:
        if isinstance(part, dict) and isinstance(part.get("id"), str):     # a window with no id keeps none (its rows
            part.setdefault("more", {})["described_id"] = part["id"]        # say so), as the openings' loop above
            part["id"] = f"{part['id']} (window)"
    parts["window"] = windows["parts"]
    # the openings whose blank escape mark the law makes moot, with why (interior/moot.py): shown, never counted
    aside = [a for a in got.get("set_aside") or [] if a.get("kind") in BUILDING_ESCAPE_KINDS]
    return {"parts": parts, "problems": got["problems"] + [p for p in windows["problems"] if p not in got["problems"]],
            "set_aside": aside}


def _moot_claims(whole) -> dict:
    """The whole description's has-none claims a blank escape mark's mootness reads under the Building Code (GOD-94):
    its basement claim alone, as has_none.read takes it beside the whole description (refused where a room or space
    below ground, an unknown space or a room off the plan may be one), and only where stated, never a reading to
    confirm (moot.Scope reads `reading`). BCNYS 1031.2 asks escape openings of "Basements and sleeping rooms", so a
    room marked not sleeping in a building with no basement needs none."""
    if not isinstance(whole, dict):
        return {}
    claims, _ = has_none.read(whole)
    return {k: v for k, v in claims.items() if k in moot.NONE_OF_BUILDING}


WINDOW = "window"
# the kinds a house says it has none of that leave no walking surface but its floors and stairs under a window
# (model_measurement/interior/windows.py stair_points: a ramp, alternating tread device or ship's ladder in a room puts
# the floor below its window above the room's floor)
NO_WALKING = ("ramp", "alternating_tread_device", "ships_ladder")


def _house_windows(interior, stated_stories=None) -> dict:
    """The house law's windows (model_measurement/interior/windows.py, as the Building Code's 1015.8 reads them), for
    R321.2.1's fall protection: every window of the description's openings, each part named WINDOW_AS from its
    opening's id (a part id is one part across every kind, and the opening's id is its escape opening's too), its
    description id kept in `more`. A house's trusted `has_none` claims of no ramps, alternating tread devices or ship's
    ladders (not a reading to confirm) stand for those lists, empty, as the windows' stair reading needs them, never
    over a list the description gives."""
    whole = interior
    if isinstance(interior, dict):
        claims, _ = has_none.read(interior)
        lists = {has_none.KINDS[k]["list"]: [] for k in NO_WALKING
                 if k in claims and not claims[k]["reading"] and has_none.KINDS[k]["list"] not in interior}
        whole = {**interior, **lists}
    got = measure_windows(whole, stated_stories)
    for part in got["parts"] or []:
        if isinstance(part, dict) and isinstance(part.get("id"), str) and part["id"] != COMPLETE_PART:
            part.setdefault("more", {})["described_id"] = part["id"]
            part["id"] = WINDOW_AS.format(id=part["id"])
    return got


def _route_facts(interior, values, scope=None) -> dict:
    """The building's facts the routes read where a stair discharges through the level of exit discharge (BCNYS
    1028.2, model_measurement routes/discharge_level.py): its sprinkler systems as they count
    (code_scope.building_measures: an NFPA 13R one only where 903.3.1.2's limits are known to hold) and the stated
    construction (the level separated from below, the vestibule's fire partition), from the check's values and the
    description's building block, as _law_values merges them; a fact not stated is left out (not known). And the
    stated occupancy groups as given (GOD-249: a door's landing is read to 36 in only where every one is R-3 or U,
    routes._short_landing), left out where not stated as a list; and whether code_scope.decide's answer `scope`
    settles the building as at most two dwelling units (r3_decided), with its words."""
    block = interior.get("building") if isinstance(interior, dict) else None
    given = {k: v for k, v in (values or {}).items() if k in code_scope.FACTS}
    merged = {**given, **(block if isinstance(block, dict) else {})}
    out = code_scope.building_measures(merged, interior)
    if isinstance(merged.get("occupancy_groups"), list):
        out["occupancy_groups"] = list(merged["occupancy_groups"])
    # GOD-249 (the coordinator: one source of truth, never the units worked out again here): the 36 in landing only
    # where code_scope.decide's own answer settles the building as at most two dwelling units, not Group R-2
    # never on groups read only on the architect's confirmation against what disagrees (GOD-264): a landing read to
    # 36 in on them would rest on it in measuring, where no row's formula names the groups to cite it (review round
    # 2, #750): 44 in, as for any building not settled as at most two dwelling units
    out["r3_decided"] = r3_decided(scope) and not (isinstance(scope, dict) and scope.get("confirmed"))
    if isinstance(scope, dict) and isinstance(scope.get("why"), str):
        out["decided_why"] = scope["why"]
    return out


def r3_decided(scope) -> bool:
    """Whether code_scope.decide's answer (`scope`) settles the building as one 1010.1.5's 36 in landing may be read
    for: decided (not needs review), the dwelling units it counted in the building (its facts' building_units) two or
    fewer (its Group R-2 answer, 310.3, counts 3 or more). Its R-3 answers (a two-family dwelling without separate
    means of egress, 310.4; a house of more than three stories) say so; one that counts no units (a use none of
    R101.2's dwellings, groups alone, the architect's choice of the Building Code) doesn't, so 44 in."""
    if not isinstance(scope, dict) or scope.get("code") is None:
        return False
    units = (scope.get("facts") or {}).get("building_units")
    return isinstance(units, int) and not isinstance(units, bool) and units <= 2


def _routes_once(memo: dict | None, interior, ground, stated_stories, facts) -> dict:
    """measure_routes(interior, ground, stated_stories, facts), worked once per check for every law that asks it with
    the same inputs (the Building Code and the Existing Building Code both read the routes: Europa measured them twice,
    85 s each). The result is kept as measured and each law given its own deep copy (a law's occupant loads are written
    into its parts); the key is a hash of all four inputs as JSON. Within one check every law passes the same
    description and ground, and works the stories and facts by the same functions from the same values, so the key
    tells apart any inputs that differ there (JSON alone would take a tuple for a list, test_routes_once). `memo` None:
    measured afresh."""
    if memo is None:
        return measure_routes(interior, ground=ground, stated_stories=stated_stories, facts=facts)
    try:
        key = hashlib.sha256(json.dumps([interior, ground, stated_stories, facts], sort_keys=True, default=repr,
                                        allow_nan=True).encode("utf-8")).hexdigest()
    except (TypeError, ValueError, RecursionError):     # inputs JSON can't hold (keys of mixed kinds): afresh
        return measure_routes(interior, ground=ground, stated_stories=stated_stories, facts=facts)
    if key not in memo:
        memo[key] = _routes_kept(interior, ground, stated_stories, facts)
    return copy.deepcopy(memo[key])


def _routes_kept(interior, ground, stated_stories, facts) -> dict:
    """measure_routes(...), kept across checks (a long-running worker's next check) by the exact inputs: the
    SHA-256 of all four pickled, so every number to the bit and every type (a tuple is not a list, 1 not 1.0) is in
    the key, and equal bytes mean equal inputs. Besides these, the routes read only the part kinds (rule_format's
    parts.yaml, read once per process by parts.registry(), so never changed under a running worker) and no clock or
    setting: the same inputs give the same routes (the speed table's "again" checks it byte for byte on every recorded
    model), so
    a check again, or after an edit that leaves the inside alone (the lot, the massing, a zoning fact), takes the
    routes as they were measured. What is kept is the result pickled: each caller gets a fresh copy. Only the real
    measure_routes is kept (a test's stand-in never is); inputs pickle can't take are measured afresh."""
    if measure_routes is not _MEASURE_ROUTES:
        return measure_routes(interior, ground=ground, stated_stories=stated_stories, facts=facts)
    try:
        key = hashlib.sha256(pickle.dumps((interior, ground, stated_stories, facts),
                                          protocol=pickle.HIGHEST_PROTOCOL)).digest()
    except (pickle.PicklingError, TypeError, AttributeError, RecursionError, ValueError):
        return measure_routes(interior, ground=ground, stated_stories=stated_stories, facts=facts)
    with _ROUTES_LOCK:
        frozen_routes = _ROUTES_KEPT.get(key)
        if frozen_routes is not None:
            _ROUTES_KEPT.move_to_end(key)
    if frozen_routes is None:
        got = measure_routes(interior, ground=ground, stated_stories=stated_stories, facts=facts)
        frozen_routes = pickle.dumps(got, protocol=pickle.HIGHEST_PROTOCOL)
        with _ROUTES_LOCK:
            _ROUTES_KEPT[key] = frozen_routes
            while len(_ROUTES_KEPT) > _ROUTES_MOST:
                _ROUTES_KEPT.popitem(last=False)          # the least recently used goes first
    return pickle.loads(frozen_routes)


_MEASURE_ROUTES = measure_routes
_ROUTES_KEPT: "OrderedDict[bytes, bytes]" = OrderedDict()   # SHA-256 of the inputs pickled -> the routes pickled
_ROUTES_LOCK = threading.Lock()                  # the Rhino command may check from more than one thread
_ROUTES_MOST = 4                                 # models kept (a few MB each): the ones an architect is editing


def _house_openings_left_out(rules, interior, parts: dict, claims=None):
    """The house's escape openings, and one standing for those the model may leave out within each room a rule asks
    for one (`for_each` escape opening, `within` the room's kind, `when_none` fail or needs review: R319.1's
    "every sleeping room shall have not less than one operable emergency escape and rescue opening"; chosen by the
    rule's shape, never its id) that is sent none, where the model doesn't say its openings are complete
    (model_measurement.interior.openings_left_out_in). A room with one sent needs none: only its required opening must
    meet R319.2 to R319.4, Gordium's reading to confirm (docs/decisions/2026-12-24_extra_escape_openings_r319.md)."""
    found = parts.get("emergency_escape_opening")
    if not isinstance(found, list):
        return found
    kinds = dict.fromkeys(r["within"] for r in rules or [] if isinstance(r, dict)
                          and r.get("for_each") == "emergency_escape_opening" and isinstance(r.get("within"), str)
                          and r.get("when_none") in ("fail", "needs_review"))
    # a kind given but not read (a room that can't be read leaves the sleeping rooms unread): no room list to trust,
    # so one stand-in within no room (openings_left_out_in: round 5 of GOD-217)
    rooms = None if any(k in parts and not isinstance(parts[k], list) for k in kinds) else \
        [p for k in kinds if isinstance(parts.get(k), list) for p in parts[k]]
    return found + openings_left_out_in(interior, rooms, found, claims)


def _measured(law: dict, interior, readings: dict, ground: dict | None = None, values: dict | None = None,
              routes_memo: dict | None = None, scope=None) -> dict:
    """The parts a law's rules read, measured once per kind of reading: the house code's from the interior measuring
    (model_measurement.interior), the Building Code's from the routes (model_measurement.routes: story, space,
    corridor and every door) and, for its stairs and guards, the interior measuring's (_stairs_and_guards), in the
    same shape. `values`: the check's own, whose building facts (code_scope.FACTS) the rules read beside the
    description's `building` block (_law_values), so the assembly seating reads the same occupancy groups (review
    round 2)."""
    kind = ROUTES if law.get("scope") == code_scope.BUILDING or law.get("runs_for") else "interior"
    stairs = kind == ROUTES and _reads_interior(law)
    escape = kind == ROUTES and _reads_escape(law)
    if stairs:
        kind = ROUTES_AND_INTERIOR
    if escape:
        kind = f"{kind} and the interior's {ESCAPE}"          # its own readings key (section group 8a)
    if kind not in readings:
        if kind.startswith(ROUTES):
            got = _routes_once(routes_memo, interior, ground, _routes_stories(interior, values),
                               _route_facts(interior, values, scope))
            # 1004.5: each room's function's load, from the law's own Table 1004.5, or the one of a law it cites (the
            # Existing Building Code has none: its occupant loads are the Building Code's, cross-law citation)
            factors = next((f for f in [Path(law["folder"]) / OCCUPANT_LOAD_FACTORS]
                            + [c / OCCUPANT_LOAD_FACTORS for _, c in cited_folders(Path(law["folder"]))]
                            if f.exists()), Path(law["folder"]) / OCCUPANT_LOAD_FACTORS)
            if factors.exists() and isinstance(interior, dict):
                block = interior.get("building")
                stated = {**{k: v for k, v in (values or {}).items() if k in code_scope.FACTS},
                          **(block if isinstance(block, dict) else {})}       # as _law_values merges them
                load_factors = occupant_load.factors_of(factors)
                routes_parts = copy.deepcopy(got["parts"])       # as measured, for setup_facts' loads again
                # the rooms the routes read: an outdoor room (a porch, balcony, deck or terrace) holds no load
                occupant_load.apply(got["parts"], outdoor.indoors(interior)[0], load_factors, block, stated)
                # the most occupants any story can hold, a building measure (1007.1.2's flag: three exits from 501)
                most = occupant_load.greatest_story_load(got["parts"], got.get("building"), stated)
                # the most dwelling and sleeping units the building contains (907.2.9.1's third condition, GOD-93):
                # from what the architect states, never Gordium's own grouping
                units = units_at_most.units_at_most(got["parts"], got.get("building"), stated, values)
                lv = got.setdefault("building", {"measures": {}, "not_measured": {}, "more": {}})
                for k in ("measures", "not_measured", "more"):
                    lv.setdefault(k, {}).update(most[k])
                    lv[k].update(units[k])
            work_area.corridor_story_figures(got["parts"])   # the story's load, once worked out (EBCNYS 804.8)
            # a change in level of 1/4 in or less walked: the figures added here from the routes stand on it too
            confirm_level_changes(got["parts"], got.get("building"))
            inside = [_stairs_and_guards(interior, _stated_stories(interior, values))] if stairs else []
            if stairs:
                # each flight's room (in an exit stair enclosure, so no dwelling-unit exception reaches it) and its
                # risers, for the Building Code's stair rules alone (section group 7c)
                # (a room read as outdoors is no space of the routes, and never an exit enclosure: review round 2)
                spaces = list(got["parts"].get("space") or []) + [
                    {"id": rid, "measures": {"space_is_exit": False}} for rid in sorted(outdoor.outdoor_ids(interior))]
                stair_rooms.apply(inside[0]["parts"].get("stair"), interior, spaces)
            inside += [_escape_openings(interior, _routes_stories(interior, values))] if escape else []
            problems = [str(p) for p in got["problems"]]
            parts = dict(got["parts"])
            refused, aside = {}, []
            for one in inside:
                problems += [str(p) for p in one["problems"] if str(p) not in problems]
                parts.update(one["parts"])
                refused.update(one.get("refused") or {})
                aside += one.get("set_aside") or []
            if escape:                                # each sleeping room linked to its story and doors (8a)
                block = interior.get("building") if isinstance(interior, dict) else None
                facts = {**{k: v for k, v in (values or {}).items() if k in code_scope.FACTS},
                         **(block if isinstance(block, dict) else {})}       # as _law_values merges them
                # 8d: the law's limits, which comply; 1007.1.1's separation with the law's own kinds (Chapter 9)
                escape_openings.link(parts, interior, law.get("rules"), law.get("kinds"), facts)
            readings[kind] = {"parts": parts, "problems": problems, "not_checked": [], "has_none": {},
                              "refused": refused, "building": got.get("building"), "set_aside": aside,
                              # a statement held back or refused, with why: words only, for the rows (GOD-223)
                              **({"has_none_unused": unused} if (unused := has_none.unused(interior)) else {})}
            if factors.exists() and isinstance(interior, dict):
                readings[kind].update(routes_parts=routes_parts, load_factors=load_factors)
        else:
            readings[kind] = measure_interior(interior, stated_stories=_stated_stories(interior, values))
            # and the escape openings the model may leave out (GOD-217, as the Building Code's: GOD-214), where it
            # doesn't say its openings are every window and door: one within each room asked for one and sent none
            readings[kind]["parts"]["emergency_escape_opening"] = _house_openings_left_out(
                law.get("rules"), interior, readings[kind]["parts"], readings[kind].get("has_none"))
            # the house law's rooms in the work area of work on an existing house (R313.1.2, BO105.9: the finished
            # basement bedroom), read here, never by the interior measuring every host's conformance compares
            readings[kind]["parts"][WORK_AREA_ROOM] = work_area_rooms(interior)
            # and the rooms of an addition to it (R313.1 by BO106.1: the rear addition)
            readings[kind]["parts"][ADDITION_ROOM] = addition_rooms(interior)
            # and, where the work is stated a change of occupancy (read as the house guard reads it), every room but an
            # addition's (BO107.2.3: the change of occupancy); none where it isn't stated so
            block = interior.get("building") if isinstance(interior, dict) else None
            change = existing_work.change_of_occupancy(block, values)[0]
            readings[kind]["parts"][OCCUPANCY_ROOM] = occupancy_rooms(interior) if change is True else []
            # and every window, for its fall protection (R321.2.1; BO102.6.3 for a replacement window: window
            # replacement), only where a rule of the law reads windows
            if any(isinstance(r, dict) and r.get("for_each") == WINDOW for r in law.get("rules") or []):
                windows = _house_windows(interior, _stated_stories(interior, values))
                readings[kind]["parts"][WINDOW] = windows["parts"]
                readings[kind]["problems"] = list(readings[kind]["problems"]) + [
                    p for p in windows["problems"] if p not in readings[kind]["problems"]]
    return readings[kind]


def _law_values(law: dict, values: dict, allowed: dict, building, interior=None, measured=None,
                place=None) -> tuple[dict, dict]:
    """The building values and allowed values a law's rules read: the check's own, and for the Building Code the
    building block's measures (code_scope.building_measures: occupancy group, sprinkler system...). A proposed
    measure's kind (the law's drafted/records/proposed_measures.yaml) is added only for one given a value, so a law
    reads exactly what it did where none is given; but the Building Code's every one, so a fact the architect
    hasn't stated is an unknown its rules read as their worked examples do (rule_format: three-valued, "True or
    unknown is True"), never a whole formula unread: a travel distance within every limit isn't held for an
    unstated balcony increase it doesn't need (2026-11-23). `interior`, the description checked, gives the rooms'
    functions (code_scope.assembly_spaces_from_rooms: section group 9h). `measured`, the law's parts as _measured gives
    them: the routes' building measures from the model's levels (model_measurement.routes.story_place.building: the
    most stories the building can have, nothing below its level of exit discharge), each only where measured."""
    is_bc = law.get("scope") == code_scope.BUILDING or bool(law.get("runs_for"))   # the EBCNYS reads the same facts
    if is_bc:
        if law.get("runs_for"):
            # the stated level read only under the work area method (GOD-81): set aside under another or none
            building, values = existing_work.without_level(building, values)
        if law.get("runs_for") and existing_work.level_contradiction(building, interior, values):
            # its stated level left out where the work area drawn contradicts it, from the building block and the
            # check's values alike (review round 1 of part c2: a level sent in the values was still read)
            building = existing_work.level_checked(building, interior, values)
            values = {k: v for k, v in values.items() if k != existing_work.LEVEL_FACT}
        if law.get("runs_for") and (split := existing_work.two_ways(building, values)):
            building = {k: v for k, v in building.items() if k not in split}       # stated two ways: neither read
            values = {k: v for k, v in values.items() if k not in split}
        given = {k: values[k] for k in code_scope.FACTS if k in values}
        stated = code_scope.building_measures({**given, **(building if isinstance(building, dict) else {})}, interior)
        # Table 601's ratings (B4): the description's walls and floors, never a value the caller sent
        from design_checker import element_ratings
        values = {k: v for k, v in values.items() if k not in element_ratings.NAMES + element_ratings.SAID}
        stated.update(element_ratings.measures(interior))
        if why := element_ratings.not_read(interior):
            stated[element_ratings.NOT_READ] = why           # the add-in's reasons, for the rows' words (review round 2)
        # why each measure the ratings sent leave out isn't measured, and the walls or floors it names (the Stack B
        # eval's P2): for the rows' words and their cards' objects, never a formula's
        why, ids, fixes = element_ratings.reasons(interior)
        if why:
            stated[element_ratings.REASONS] = why
        if ids:
            stated[element_ratings.ELEMENTS] = ids
        if fixes:
            stated[element_ratings.FIXES] = fixes
        # the where-provided facts and the ramps' measure only as building_measures works them out (the block over the
        # check's values, a No the model contradicts set aside): never read back from the values (review round 1)
        features = set(code_scope.WHERE_PROVIDED) | {code_scope.RAMPS}
        values = {**{k: v for k, v in values.items() if k not in features}, **stated,
                  **_stated_over_measured(_measured_building(measured)["measures"], stated)}
        # the facts as stated, beside the measures worked out from them: a rule set aside says what was stated, and a
        # building of two or more groups knows its groups (set_aside.py); read by no formula
        values[set_aside.GIVEN] = code_scope._given({**given, **(building if isinstance(building, dict) else {})})[0]
        for fact, (sure, words) in code_scope.lot_shows(values, place).items():   # a hotel use, rooms let: a special use
            clashed = values.get(code_scope.FEATURE_CLASHES) or {}
            if sure and fact in clashed and fact not in values and (
                    code_scope.MAY_BE in str(clashed[fact]) or code_scope.UNREADABLE in str(clashed[fact])):
                # a No already set aside beside what only may show it: the lot's sure showing is the stronger
                # contradiction, and says so (review round 4)
                values[code_scope.FEATURE_CLASHES] = {**clashed, fact: words}
                continue
            if values.get(fact) is False:
                del values[fact]
                values[code_scope.FEATURE_CLASHES] = {**(values.get(code_scope.FEATURE_CLASHES) or {}), fact: words}
            elif fact not in values and sure:
                values[fact] = True
            elif fact not in values:          # may: no answer would settle it (Yes keeps it, No isn't read): not asked
                unread = dict(values.get(code_scope.FEATURE_UNREAD) or {})
                held = str(unread.get(fact, ""))      # the model's to fix stays so, and so does the architect's own
                if code_scope.UNREADABLE not in held and code_scope.ANSWER_UNREAD not in held:     # unreadable answer
                    unread[fact] = words
                values[code_scope.FEATURE_UNREAD] = unread
        if values.get("use") in code_scope.CARE_LOT_USES:   # a day care use shows care, whatever is stated
            values["care_facility"] = True
    kinds = {k: v for k, v in (law.get("kinds") or {}).items() if (is_bc or k in values) and k not in allowed}
    return values, ({**allowed, **kinds} if kinds else allowed)


# what the architect states that the model's levels can't show, over the levels' facts: a floor more than 30 ft below
# the level of exit discharge (405.1: underground_building), a floor more than 75 ft up (202: high_rise_building)
STATED_OVER = {"underground_building": ("stories_above_lowest_at_most", "no_level_below_exit_discharge",
                                        "no_intermediate_level", "story_occupant_loads_at_most",
                                        units_at_most.UNITS_MOST),
               "high_rise_building": ("stories_above_lowest_at_most", "no_level_below_exit_discharge",
                                      "no_intermediate_level", "story_occupant_loads_at_most",
                                      units_at_most.UNITS_MOST)}


def _stated_over_measured(measures: dict, stated: dict) -> dict:
    """The routes' building measures but those a stated fact says the model doesn't hold every floor for: a stated
    underground building has floors below its level of exit discharge, a stated high-rise more stories than a model of
    a few levels holds, so the levels' facts are left out (unknown: their flags stay a person's check)."""
    drop = {m for fact, ms in STATED_OVER.items() if stated.get(fact) is True for m in ms}
    return {k: v for k, v in measures.items() if k not in drop}


def _measured_building(measured) -> dict:
    """The routes' building measures (story_place.building's {measures, not_measured, more}), or none where the law
    isn't measured from the routes (the house code's interior measuring gives none)."""
    got = (measured or {}).get("building") if isinstance(measured, dict) else None
    if not isinstance(got, dict) or not isinstance(got.get("measures"), dict):
        return {"measures": {}, "not_measured": {}, "more": {}}
    return got


def _measures_from_groups(values, building, interior, groups) -> frozenset:
    """The names a rule reads that rest on the stated groups in this check: the groups and what code_scope.DERIVED
    works out from them (GROUP_MEASURES), what the groups set aside (_without_groups: a No beside them), and every
    building measure whose value the groups change (code_scope.building_measures with and without them: the NFPA 13R
    heights, the hazards, care...), so a row resting on them by any road says so (review round 1, #750)."""
    given = {k: v for k, v in (values or {}).items() if k in code_scope.FACTS}
    whole = {**given, **(building if isinstance(building, dict) else {})}
    bare = _without_groups(whole, groups)
    try:
        full, without = code_scope.building_measures(whole, interior), code_scope.building_measures(bare, interior)
    except Exception:
        full, without = {}, {}
    changed = {m for m in set(full) | set(without) if full.get(m, None) != without.get(m, None)}
    return frozenset(GROUP_MEASURES | changed | (set(whole) - set(bare)))


def _reads_groups(rule, names=GROUP_MEASURES) -> bool:
    """Whether a rule's formulas (applies_when, check, met_when and each review_when's) name the groups or a measure
    resting on them (`names`: _measures_from_groups); a formula that can't be read is taken to (said, never left
    unsaid)."""
    if not isinstance(rule, dict):
        return False
    texts = [rule.get(k) for k in ("applies_when", "check", "met_when")] + \
        [w.get("when") if isinstance(w, dict) else w for w in rule.get("review_when") or []]
    for text in texts:
        if isinstance(text, str) and text.strip():
            try:
                if formula_names(text) & names:
                    return True
            except Exception:
                return True
    return False


def _then(words, said: str) -> str:
    """`said` after `words` as its own sentence: a full stop first where `words` ends without one ("...: needs
    review" then "It reads..."), never run on (review, d304a94ea)."""
    words = words.strip() if isinstance(words, str) else ""
    if not words:
        return said
    ended = words.rstrip(")\"'\u201d")[-1:] in (".", "!", "?")   # a stop, or one inside closing marks: '...).'
    return f"{words} {said}" if ended else f"{words.rstrip(':;, ')}. {said}"


def _cite_confirmation(items: list[dict], law: dict, sure: dict, rows: list[dict] | None = None) -> list[dict]:
    """Each item whose rule reads the groups, with the confirmation it rests on (CONFIRMED_ROW) after its own words;
    and each of those rules' rows marked `groups_confirmed` too (a row with no line of its own, a not-applicable one
    folded away, still says it: the invariant test_groups_confirmed_cited)."""
    names = sure.get("reads", GROUP_MEASURES)
    reading = {r["id"] for r in law["rules"] if isinstance(r, dict) and isinstance(r.get("id"), str)
               and _reads_groups(r, names)}
    for row in rows or []:
        if row.get("rule") in reading:
            row["groups_confirmed"] = True
    said = CONFIRMED_ROW.format(groups=code_scope._groups_words(sure["groups"]), by=sure["by"], at=sure["at"],
                                mark=sure["mark"])
    out = []
    for i in items:
        if i.get("rule") in reading:
            i = {**i, "reason": _then(i.get("reason"), said),
                 "detail": {**i["detail"], "line": _then(i["detail"].get("line"), said)}
                 if isinstance(i.get("detail"), dict) else i.get("detail"), "groups_confirmed": True}
        out.append(i)
    return out


def _without_groups(facts, groups=None):
    """The building block or the check's values without the stated occupancy groups, nor any measure worked out from
    them (code_scope.DERIVED): unknown to every rule (GOD-259). What the stated `groups` show stays unread too: a
    stated No beside them (special rooms or uses beside Group R-1 or I-3, code_scope.GROUPS_SHOW; care beside I-1,
    I-2 or R-4, CARE_GROUPS) is left out, never read once the groups that set it aside are (review round 2: the No read
    took 128 whole-building flags from needs review to not applicable)."""
    if not isinstance(facts, dict):
        return facts
    derived = {m for m, (fact, _) in code_scope.DERIVED.items() if fact == "occupancy_groups"}
    groups = set(g for g in groups or [] if isinstance(g, str))
    shown = ({"special_rooms_or_uses"} if groups & set(code_scope.GROUPS_SHOW) else set()) | (
        {"care_facility"} if groups & set(code_scope.CARE_GROUPS) else set())
    return {k: v for k, v in facts.items() if k != "occupancy_groups" and k not in derived
            and not (k in shown and v is not True)}


def _scope_items(law: dict, scope: dict) -> list[dict]:
    """The law's line on which code governs: needs review where code_scope can't tell (first in each candidate's
    section); for the Building Code chosen, a line saying why (counted toward nothing). None for the Residential Code
    chosen: a house's check reads exactly as before, the decision in the result's `code_scope`."""
    cites = ", ".join(c["section"] for c in scope["cites"])
    if scope["code"] is None:
        item = _own_item(law, f"{law['short'].lower()}.{SCOPE_ID}", SCOPE_OPEN_NAME, present.REVIEW,
                         SCOPE_OPEN_WHY.format(why=scope["why"], cites=cites, ask=scope["ask"]))
    elif scope["code"] == code_scope.BUILDING:
        book = _book(law)
        item = _own_item(law, f"{law['short'].lower()}.{SCOPE_ID}", SCOPE_NAME.format(book=book),
                         present.NOT_APPLICABLE, SCOPE_WHY.format(book=book, why=scope["why"], cites=cites))
    else:
        return []
    item["detail"]["citation"] = cites
    item["code_scope"] = dict(scope)
    return [item]


def fingerprint(interior) -> str | None:
    """sha256 of the interior description checked (its JSON, keys sorted), so a result says exactly which interior
    it was worked out from; None when none was given."""
    if interior is None:
        return None
    text = json.dumps(_plain(interior), sort_keys=True, ensure_ascii=True, default=repr, allow_nan=True)
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def _plain(x):
    """The description with every mapping key as text (a YAML key may be a number: `1: a`), each non-text key
    written with its type so `1` and `"1"` stay apart, for a fingerprint that never fails."""
    if isinstance(x, dict):
        return {(k if isinstance(k, str) else f"{type(k).__name__}:{k!r}"): _plain(v) for k, v in x.items()}
    if isinstance(x, (list, tuple)):
        return [_plain(v) for v in x]
    return x


def _shown(path) -> str | None:
    if path is None:
        return None
    try:
        return Path(path).relative_to(REPO).as_posix()
    except ValueError:
        return Path(path).as_posix()


def _law_items(law, measured, values, allowed, rows, results, stated=frozenset()) -> list[dict]:
    if law["problems"]:
        why = "; ".join(law["problems"][:3]) + (f" (and {len(law['problems']) - 3} more)" if len(law["problems"]) > 3
                                                 else "")
        again = law.get("revalidation") or {}
        state = again.get("state")
        if state == revalidation.RUNNING:       # it is being published: the "run publish" advice isn't the reader's
            why = "; ".join(w.removesuffix(f": run {PUBLISH}") for w in law["problems"][:3])
        elif state in (revalidation.FAILED, revalidation.CHANGED):
            why = _few(again.get("why") or [why])
        words = {revalidation.RUNNING: REVALIDATING, revalidation.FAILED: REVALIDATION_FAILED,
                 revalidation.CHANGED: RESTART}.get(state) or (UNPUBLISHED if law.get("unpublished") else BAD_RULES)
        name = {revalidation.RUNNING: REVALIDATING_NAME, revalidation.CHANGED: RESTART_NAME}.get(state,
                                                                                                    "{short} rules")
        restart = revalidation.restart_words(again.get("why") or [])
        down = (REVALIDATING_DOWN if state == revalidation.RUNNING
                else _down_of(restart) if state == revalidation.CHANGED else None)
        return [_own_item(law, f"{law['short'].lower()}.rules", name.format(short=law["short"]), present.REVIEW,
                          words.format(title=law["title"], why=why, words=restart),
                          **({"down": down} if down else {}))]
    claims = measured.get("has_none") or {}
    got = each_part.check_parts(law["rules"], measured["parts"], values, allowed, claims, measured.get("refused"),
                                section_of=_holder_section(law), unused=measured.get("has_none_unused"))
    rows += got["rows"]
    for key, answer in got["results"].items():   # one rule id in two laws: the more cautious answer, never kinder
        results[key] = part_rules.rule_result([{"outcome": answer}] + ([{"outcome": results[key]}]
                                                                       if key in results else []))
    by_id = {r["id"]: r for r in law["rules"] if isinstance(r, dict) and isinstance(r.get("id"), str)}
    # each part's row with its values (the building's, then its part's own): another rule's reading shows only on
    # the rows it settles (its `when`)
    shown = [r for r in got["rows"] if r["outcome"] in each_part.STATUS]
    of_row = shown if len(shown) == len(got["items"]) else [None] * len(got["items"])   # never paired wrongly
    out = [_decorated(i, law, by_id.get(i["rule"]), {**part_rules.building_values(values), **r["values"]} if r else None,
                      _part_kinds(allowed, by_id.get(i["rule"])))
           for i, r in zip(got["items"], of_row)]
    # a rule not written for each part is never dropped in silence: its own needs-review row and answer
    for n, rule in enumerate(law["rules"], 1):
        if isinstance(rule, dict) and not part_rules.is_part_rule(rule) and rule.get("kind") == "flag":
            out.append(_held_words(_flag_item(law, rule, each_part._key(rule, n), values, allowed, results, stated,
                                              _measured_building(measured)), measured.get("has_none_unused")))
        elif isinstance(rule, dict) and not part_rules.is_part_rule(rule):
            key = each_part._key(rule, n)
            results[key] = part_rules.rule_result([{"outcome": "needs_review"}] + ([{"outcome": results[key]}]
                                                                                   if key in results else []))
            item = _own_item(law, f"{law['short'].lower()}.{key}", law["short"], present.REVIEW, NOT_PER_PART)
            out.append({**_decorated({**item, "rule": key}, law, rule), "reason": NOT_PER_PART})
    out += [_own_item(law, f"{law['short'].lower()}.interior#{n}", "Interior drawing", present.REVIEW,
                      INTERIOR_PROBLEM.format(why=why)) for n, why in enumerate(measured["problems"], 1)]
    out += [_own_item(law, f"{law['short'].lower()}.skipped#{n}", f"{skip.get('name') or skip.get('id')}: not checked",
                      present.REVIEW, _skipped(skip, claims))
            for n, skip in enumerate(measured["not_checked"], 1)]
    out += [_has_none_item(law, kind, claim, got["set_aside"].get(kind) or [], by_id) for kind, claim in claims.items()]
    out += _moot_items(law, measured.get("set_aside") or [])
    # every row not applicable (left out of the panel; a claim's item counts toward nothing): never a law that
    # vanishes from the answer, or reads as checked when nothing was
    if not [i for i in out if i["status"] != present.NOT_APPLICABLE]:
        out.append(_own_item(law, f"{law['short'].lower()}.nothing_applied", f"{law['short']}: nothing checked",
                             present.REVIEW, NOTHING_APPLIED.format(title=law["title"])))
    return out


FLAG_WHY = "A person checks this (Gordium doesn't decide it): {note}"
# BCNYS 1003.5's flag where the routes walked a change in level of 1/4 in or less as one floor (the routes' LEVEL_READINGS)
ELEVATION_CHANGE = {"general.bc_1003_5_elevation_change"}
FLAG_LEVEL_READING = (" Gordium's reading, to confirm: a change in level of 1/4 in or less is walked as the same floor, "
                      "as ICC A117.1 303.2 lets it be vertical: {where}.")
# a flag set aside where what sets it aside can't be said in the marks' words (set_aside.words): never the formula
FLAG_NOT_APPLICABLE = "Not applicable to what you stated"
# a flag set aside on a where-provided feature the architect states the building has none of
# (code_scope.WHERE_PROVIDED): what was stated, in the mark's words, and that it rests on the statement alone
FLAG_FEATURE_NONE = ("Not applicable, as you stated: the building has {none}. This rests on your statement, not on "
                     "the model: if the building has one, this applies")
FEATURE_SAID = "{none} ({mark}: No)"
RAMPS_SAID = "{none} ({tick}, ticked)"
# a flag in review because the model contradicts a where-provided feature stated No (code_scope.FEATURE_CLASHES)
FLAG_FEATURE_CLASH = (" This contradicts what you stated: {what}. Gordium doesn't take the statement, so this stays a "
                      "person's check: correct the answer or the model.")
FEATURE_CLASH_WHY = "{what}: correct {mark} (it says No) or the model"
RAMPS_CLASH_WHY = "{what}: untick {mark} or correct the model"
# the "no ramps" tick beside ramps the model sends that can't be read: never a contradiction (the tick may be right,
# review round 7); the card stays RAMPS_CLASH_WHY's
FLAG_TICK_UNREAD = (" Gordium can't check the tick: {what}. It isn't taken until the model's ramps can be read: untick it "
                    "or correct the model.")
# a flag in review whose feature the model may show, though what it sends can't be read (code_scope.FEATURE_UNREAD)
FLAG_FEATURE_UNREAD = " Gordium can't tell whether the building has it: {what}. No answer settles this, so it isn't asked."
FEATURE_UNREAD_WHY = "{what}: correct it in the model"
FEATURE_MAY_WHY = "{what}: a person checks whether it is"
# a stated No beside what Gordium can't read (train 6's review): not taken, the model's to fix
FLAG_FEATURE_UNREAD_NO = " Gordium can't check your No: {what}. It isn't taken until the model can be read."
FEATURE_UNREAD_NO_WHY = "{what}: correct it in the model so Gordium can check your No"
# a stated No beside something that only may be the feature (a room's function, a lot's use): not taken, never called
# a contradiction (the No may be right): a person checks (review round 3)
FLAG_FEATURE_MAY_NO = " Gordium doesn't take your No beside it: {what}; a person checks whether it is."
FEATURE_MAY_NO_WHY = "{what}: Gordium doesn't take your No beside it; a person checks whether it is"
# a flag whose requirement a fact the architect states meets (its met_when: docs/decisions/2026-11-30_met_as_stated.md):
# never "complies" (Gordium didn't verify it), never "not applicable" (it applies, and is met as the architect says)
FLAG_MET = present.MET_WHY
# a flag set aside on what the model's levels show: the levels' own words, never the formula or "as stated"
FLAG_MEASURED = "Not applicable, as the model's levels show: {how}"
# a flag the model's levels couldn't settle: why, after the person's check
FLAG_UNMEASURED = " Gordium couldn't settle whether this applies from the model's levels: {why}."
# each measured building fact's words, and the words of the facts it stands on (story_place.building's `more`)
MEASURED_WORDS = {"stories_above_lowest_at_most": ("count_words",), "no_level_below_exit_discharge": ("below_words",),
                  "no_intermediate_level": ("count_words", "below_words", "intermediate_words"),
                  "story_occupant_loads_at_most": ("greatest_words",),
                  units_at_most.UNITS_MOST: (units_at_most.WORDS,)}


def _measured_words(names, measured_building) -> str:
    """How the routes measured the building measures among `names` (story_place.building's words, then Gordium's
    reading of the levels), or "" where none is read."""
    more = (measured_building or {}).get("more") or {}
    measures = (measured_building or {}).get("measures") or {}
    said = list(dict.fromkeys(more[k] for n in sorted(names) if n in MEASURED_WORDS and n in measures
                              for k in MEASURED_WORDS[n] if isinstance(more.get(k), str)))
    if not said:
        return ""
    return "; ".join(said) + ". " + str(more.get("levels_reading") or "").rstrip(".") + "."


def _flag_item(law: dict, rule: dict, key: str, values: dict, allowed: dict, results: dict,
               stated=frozenset(), measured_building: dict | None = None) -> dict:
    """A flag written for the whole building (no for_each: the Building Code's classification and allowances): its
    own line, needs review with the rule's words for what to check, or not applicable where its applies_when is
    stated false (outcome() over the building's values, as a zoning flag), or met as stated where its met_when holds
    on the facts the architect states (present.MET, quoting the statement). Never a pass. Where its applies_when reads
    a building measure the routes measured from the model's levels (`measured_building`, _measured_building's), its
    words say how it was measured, Gordium's reading of the levels with them."""
    from rule_format.rulebook import MET, _kinds, _outcome
    answer = _outcome(rule, values, allowed)
    # an answer that overrules one of its readings: needs review whatever is stated, so nothing to enter (GOD-198)
    over = shown_readings.overruled(rule)
    # a building of two or more groups where a stated group is one this rule is for: a person's check, never "not
    # applicable" (set_aside.py)
    reached = set_aside.groups_reached(rule.get("applies_when"), values, _kinds(allowed)) \
        if answer == "not_applicable" else []
    if reached:
        answer = "needs_review"
    results[key] = part_rules.rule_result([{"outcome": answer}] + ([{"outcome": results[key]}] if key in results
                                                                      else []))
    note = next((e.get("note") for e in rule.get("examples") or [] if isinstance(e, dict) and e.get("note")
                 and e.get("expect") == "needs_review"), None) or rule.get("notes") or rule.get("title") or key
    if answer == "not_applicable":
        when = str(rule.get("applies_when"))
        # what the architect stated that sets it aside, in the marks' words: never the formula (set_aside.words)
        status, why = present.NOT_APPLICABLE, set_aside.words(when, values, _kinds(allowed)) or FLAG_NOT_APPLICABLE
        how = _measured_words(formula_names(when), measured_building)
        if how:
            why = FLAG_MEASURED.format(how=how)
        elif none := _features_none(rule, values, allowed):
            why = FLAG_FEATURE_NONE.format(none=none)
    elif answer == MET:
        stated = code_scope.stated_words(formula_names(rule["met_when"]), values)
        status, why = (present.MET, FLAG_MET.format(stated="; ".join(stated))) if stated else \
            (present.REVIEW, FLAG_WHY.format(note=" ".join(str(note).split())))   # never met without its statement
    elif reached:
        status, why = present.REVIEW, set_aside.reached_why(values, reached)
    elif over:                                     # an answer overrules its reading (GOD-198): say so, alone
        status, why = present.REVIEW, over
    else:
        status, why = present.REVIEW, FLAG_WHY.format(note=" ".join(str(note).split()))
        when = rule.get("applies_when")
        unsettled = dict.fromkeys((measured_building or {}).get("not_measured", {}).get(n)
                                  for n in (sorted(formula_names(when)) if isinstance(when, str) and when.strip() else [])
                                  if n in MEASURED_WORDS and n not in values)
        unsettled.pop(None, None)
        if unsettled:
            why += FLAG_UNMEASURED.format(why="; ".join(unsettled))
    levels = ((measured_building or {}).get("more") or {}).get(LEVEL_READINGS)
    if rule.get("id") in ELEVATION_CHANGE and status == present.REVIEW and levels and not over:   # walked a change in
        why += FLAG_LEVEL_READING.format(where="; ".join(levels))                   # level of 1/4 in or less
    clashes = _feature_clashes(rule, values, allowed) if status == present.REVIEW and not over else []
    # a plain clash: what the model surely shows; the tick beside ramps that can't be read is no contradiction
    shown = [c for c in clashes if not c.get("unread") and code_scope.UNREADABLE not in c["what"]]
    tick_unread = [c for c in clashes if not c.get("unread") and code_scope.UNREADABLE in c["what"]]
    if shown:
        why += FLAG_FEATURE_CLASH.format(what="; ".join(c["what"] for c in shown))
    if tick_unread:
        why += FLAG_TICK_UNREAD.format(what="; ".join(c["what"] for c in tick_unread))
    if [c for c in clashes if c.get("unread") == "answer"]:
        why += " " + " ".join(c["words"].rstrip(".") + "." for c in clashes if c.get("unread") == "answer")
    if [c for c in clashes if c.get("unread") in ("model", "decide")]:
        why += FLAG_FEATURE_UNREAD.format(what="; ".join(c["what"] for c in clashes if c.get("unread") in ("model", "decide")))
    if [c for c in clashes if c.get("unread") == "model_no"]:
        why += FLAG_FEATURE_UNREAD_NO.format(what="; ".join(c["what"] for c in clashes if c.get("unread") == "model_no"))
    if [c for c in clashes if c.get("unread") == "may_no"]:
        why += FLAG_FEATURE_MAY_NO.format(what="; ".join(c["what"] for c in clashes if c.get("unread") == "may_no"))
    item = _own_item(law, f"{law['short'].lower()}.{key}", law["short"], status, why)
    waiting = _waiting_facts(rule, values, allowed, stated) if status == present.REVIEW and not over else []
    met = {"met_as_stated": {"stated": code_scope.stated_words(formula_names(rule["met_when"]), values)}} \
        if status == present.MET else {}
    return {**_decorated({**item, "rule": key}, law, rule), "reason": why,
            **({"waiting_facts": waiting} if waiting else {}), **met,
            **({"clashes": [{"key": c["key"], "field": c["field"], "words": c["words"], **({"unread": c["unread"]}
                                                                                     if c.get("unread") else {})}
                    for c in clashes]}
               if clashes else {})}


def _held_words(item: dict, unused: dict | None) -> dict:
    """A building row waiting on the "no ramps" tick, where the host held that tick back (has_none_held): its reason
    says the statement isn't used and why. Words only (GOD-223): its status, its asks and what it waits on are as
    they were."""
    why = (unused or {}).get("ramp") if isinstance(unused, dict) else None
    if why and code_scope.RAMPS in (item.get("waiting_facts") or []):
        item["reason"] = f'{item["reason"].rstrip()} {HELD_TICK.format(tick=code_scope.RAMPS_TICK, why=why.rstrip(". "))}.'
        item[HELD_ITEM_KEY] = {code_scope.RAMPS: why.rstrip(". ")}     # its card's words too (present.law_causes)
    return item


# a building row's words for the "no ramps" tick held back (_held_words); the item carries the why under
# HELD_ITEM_KEY for its card, which then says the tick isn't used rather than "not stated"
HELD_TICK = '"{tick}" is ticked, but isn\'t used: {why}'
HELD_ITEM_KEY = "has_none_unused"
HELD_CARD = "{what}: ticked, but isn't used: {why}"


def _feature_mark(fact: str) -> str:
    """The mark a where-provided fact is answered with (the "no ramps" tick for the ramps)."""
    return code_scope.RAMPS_TICK_SAID if fact == code_scope.RAMPS else code_scope.MARK[fact]


def _features_none(rule: dict, values: dict, allowed: dict) -> str | None:
    """What the architect states the building has none of, where a flag is set aside on it: the where-provided facts
    its applies_when reads that are stated No (code_scope.WHERE_PROVIDED, and the "no ramps" tick), each in its mark's
    words, only where the row would not be set aside without them (another reason, a group stated, sets it aside in
    its own words). None otherwise."""
    from rule_format.rulebook import _outcome
    when = rule.get("applies_when")
    if not isinstance(when, str):
        return None
    feats = [n for n in sorted(formula_names(when)) if (n in code_scope.WHERE_PROVIDED or n == code_scope.RAMPS)
             and values.get(n) is False]
    if not feats or _outcome(rule, {k: v for k, v in values.items() if k not in feats}, allowed) == "not_applicable":
        return None
    said = [RAMPS_SAID.format(none=code_scope.RAMPS_NONE, tick=code_scope.RAMPS_TICK_SAID) if n == code_scope.RAMPS else
            FEATURE_SAID.format(none=code_scope.WHERE_PROVIDED[n], mark=code_scope.MARK[n]) for n in feats]
    return said[0] if len(said) == 1 else ", ".join(said[:-1]) + " and " + said[-1]


def _feature_clashes(rule: dict, values: dict, allowed: dict | None = None) -> list[dict]:
    """The where-provided facts a flag's applies_when reads whose stated No the model contradicts
    (code_scope.FEATURE_CLASHES), each {key, field, what, words}: what the model shows, and the words of the card asking
    to correct the answer or the model. [] where none."""
    found = values.get(code_scope.FEATURE_CLASHES)
    found = found if isinstance(found, dict) else {}
    unread = values.get(code_scope.FEATURE_UNREAD)
    unread = unread if isinstance(unread, dict) else {}
    when = rule.get("applies_when")
    if not isinstance(when, str):
        return []
    from rule_format.rulebook import _outcome
    named = set(formula_names(when))
    # only where the answer could have set the row aside: with them all No, the row wouldn't apply (713.2 with an
    # elevator stated applies whatever the shafts answer: no card to correct it, review round 1)
    # (every other feature it reads that is blank answered No too: a shafts No beside a blank elevators answer could
    # set 713's rows aside once that is answered, review round 2)
    back = {n: False for n in named if n in found or n in unread or
            ((n in code_scope.WHERE_PROVIDED or n == code_scope.RAMPS) and values.get(n) is None)}
    if back and _outcome(rule, {**values, **back}, allowed or {}) != "not_applicable":
        return []
    out = []
    for n in sorted(named):
        if n != code_scope.RAMPS and n in found and isinstance(found[n], str) and (
                code_scope.UNREADABLE in found[n] and code_scope.ANSWER_UNREAD not in found[n]):
            # a No beside what Gordium can't read (the model's rooms or doors, a mark): not taken, never called a
            # contradiction (it may be right): the model is the architect's to fix (train 6's review); never the
            # "no ramps" tick, which is ticked, not answered No: its own words, untick it or correct the model
            out.append({"key": n, "field": None, "what": found[n], "unread": "model_no",
                        "words": FEATURE_UNREAD_NO_WHY.format(what=found[n][:1].upper() + found[n][1:])})
        elif n in found and isinstance(found[n], str) and code_scope.MAY_BE in found[n]:
            out.append({"key": n, "field": None, "what": found[n], "unread": "may_no",
                        "words": FEATURE_MAY_NO_WHY.format(what=found[n][:1].upper() + found[n][1:])})
        elif n in found and isinstance(found[n], str):
            why = RAMPS_CLASH_WHY if n == code_scope.RAMPS else FEATURE_CLASH_WHY      # the tick is ticked, not No
            out.append({"key": n, "field": code_scope.field_of(n), "what": found[n],
                        "words": why.format(what=found[n][:1].upper() + found[n][1:], mark=_feature_mark(n))})
        elif n in unread and isinstance(unread[n], str) and values.get(n) is None and code_scope.ANSWER_UNREAD in unread[n]:
            # the architect's own answer can't be read: answered again Yes or No, it settles the row
            out.append({"key": n, "field": code_scope.field_of(n), "what": unread[n], "unread": "answer",
                        "words": unread[n][:1].upper() + unread[n][1:]})
        elif n in unread and isinstance(unread[n], str) and values.get(n) is None:
            # the model may show it, but what it sends can't be read: the model is the architect's to fix (no answer
            # settles the row meanwhile, so none is asked: _waiting_facts, setup_facts)
            fix = code_scope.UNREADABLE in unread[n]          # the model's to fix; else a person's check of what it is
            out.append({"key": n, "field": None, "what": unread[n], "unread": "model" if fix else "decide",
                        "words": (FEATURE_UNREAD_WHY if fix else FEATURE_MAY_WHY).format(
                            what=unread[n][:1].upper() + unread[n][1:])})
    return out


def _waiting_facts(rule: dict, values: dict, allowed: dict, stated=frozenset()) -> list[str]:
    """The building facts a flag's applies_when waits on: where it can't be worked out from what is stated (a fact it
    reads is blank), each blank fact it reads that a Setup question answers (code_scope.field_of), in name order. []
    where it is worked out (the flag applies: a person's check), or where a blank fact has no question to answer it
    (the flag stays a person's check as it is). Words only: the row's status never reads it (the needs-review audit,
    docs/audits/2026-11-29_needs_review_audit.md: 352 of the apartment's rows, sent with no facts, showed as the
    code's words to confirm while they waited only on the occupancy group and a few yes/nos). `stated`: the building
    facts the architect sent (stated, or a value Gordium can't read: the code choice's row asks to correct it). A
    blank measure whose fact was sent (a 13R system whose 903.3.1.2 limits aren't all known; assembly spaces stated no
    beside a room that may be an assembly use; a value of the wrong kind) waits on no Setup answer, and neither does a
    fact whose blank is itself an answer (code_scope.BLANK_IS_AN_ANSWER: a standpipe or fire alarm system in part of
    the building): the row keeps its person's check (review rounds 1 and 2)."""
    from rule_format.formula import EvaluationError, FormulaError, MissingMeasure, evaluate
    from rule_format.rulebook import _kinds, set_aside_when
    when = set_aside_when(rule)              # its applies_when, and not its met_when: a fact either reads may settle it
    if not isinstance(when, str):
        return []
    try:
        evaluate(when, values, _kinds(allowed))
        return []
    except MissingMeasure:
        pass
    except (EvaluationError, FormulaError, ArithmeticError):
        return []
    blank = [n for n in sorted(formula_names(when)) if values.get(n) is None]
    clashed = {**(values.get(code_scope.FEATURE_CLASHES) if isinstance(values.get(code_scope.FEATURE_CLASHES), dict) else {}),
               **(values.get(code_scope.FEATURE_UNREAD) if isinstance(values.get(code_scope.FEATURE_UNREAD), dict) else {})}
    def asked(n):              # a Setup question answers it, and the fact it is worked out from isn't stated
        field = code_scope.field_of(n, values)
        fact = code_scope.DERIVED[n][0] if n in code_scope.DERIVED else None
        # (a No the model contradicts, the "no ramps" tick's too, is answered: its row says the clash instead)
        return field is not None and field == code_scope.field_of(n) and fact not in stated and \
            fact not in code_scope.BLANK_IS_AN_ANSWER and n not in clashed
    if not blank or not all(asked(n) for n in blank):
        return []
    return blank


def _skipped(skip: dict, claims: dict) -> str:
    """Why an escape opening isn't checked, naming only the spaces R319.1 also asks for one in that aren't settled by
    a claim (a reading claim still to confirm leaves its space named)."""
    name = skip.get("name") or skip.get("id")
    unread = [words for kind, words in SKIPPED_SPACES if (claims.get(kind) or {}).get("reading") is not False]
    if not unread:
        return SKIPPED_ALL_CLAIMED.format(name=name, why=skip.get("why"))
    where = unread[0] if len(unread) == 1 else ", ".join(unread[:-1]) + " or " + unread[-1]
    return SKIPPED.format(name=name, why=skip.get("why"), where=where,
                          are="isn't" if len(unread) == 1 else "aren't")


def _section(law: dict, rule: dict) -> str:
    """The code section a rule's first quote is in ("R318.8.1"), or "" where it can't be told."""
    first = next((s for s in rule.get("sources") or [] if isinstance(s, dict)), {})
    lines = first.get("lines") if isinstance(first.get("lines"), list) else []
    return law["section_of"](first.get("file"), first.get("page"), lines[0]) if law["section_of"] and lines else ""


def _has_none_item(law: dict, kind: str, claim: dict, keys: list, by_id: dict) -> dict:
    """One claim's item: "Ramps: not applicable", its words and source, and every rule it set aside (by title and
    section; the sections also as its citation). Status not applicable: shown, never counted (present.state). A
    claim marked as a reading ("an unfinished attic is not a habitable attic") is one to confirm: needs review."""
    rules = [by_id.get(k) or {"title": k} for k in keys]
    titled = [(str(r.get("title") or r.get("id") or ""), _section(law, r)) for r in rules]
    named = "; ".join(t if not sec or sec in t else f"{t} ({sec})" for t, sec in titled) or HAS_NONE_NO_RULES
    reading = claim.get("reading") is True
    why = (HAS_NONE_READING_WHY if reading else HAS_NONE_WHY).format(said=claim["words"], source=claim["source"],
                                                                      rules=named)
    words = claim["words"].rsplit(" has no ", 1)[-1]
    item = _own_item(law, f"{law['short'].lower()}.{HAS_NONE_ID}.{kind}",
                     (HAS_NONE_READING_NAME if reading else HAS_NONE_NAME).format(words=words[:1].upper() + words[1:]),
                     present.REVIEW if reading else present.NOT_APPLICABLE, why,
                     has_none={"kind": kind, "source": claim["source"], "reading": reading, "rules": list(keys)})
    item["detail"]["citation"] = ", ".join(dict.fromkeys(sec for _, sec in titled if sec))
    return item


def _moot_items(law: dict, aside: list) -> list[dict]:
    """The blank marks the law makes moot (interior/moot.py), one item per kind a rule of this law reads: how many, and
    each element with why. Status not applicable: shown, never counted (present.state), as an architect's No gives no
    row (the labelling eval, 2026-12-06: the measuring's set-aside list reached no one)."""
    reads = {r.get("for_each") for r in law.get("rules") or [] if isinstance(r, dict)}
    out = []
    for kind in SET_ASIDE_NAME:
        mine = [a for a in aside if isinstance(a, dict) and a.get("kind") == kind]
        if not mine or kind not in reads:
            continue
        one, many = SET_ASIDE_NOUN[kind]
        each = "; ".join(f"{a.get('name') or a.get('id')}: {a.get('why')}" for a in mine)
        item = _own_item(law, f"{law['short'].lower()}.{SET_ASIDE_ID}.{kind}",
                         SET_ASIDE_NAME[kind].format(n=len(mine), noun=one if len(mine) == 1 else many,
                                                   an="an " if len(mine) == 1 else "", s="" if len(mine) == 1 else "s"),
                         present.NOT_APPLICABLE, SET_ASIDE_WHY.format(what=SET_ASIDE_WHAT[kind], each=each),
                         set_aside={"kind": kind, "elements": [{k: a.get(k) for k in ("id", "name", "why")}
                                                               for a in mine]})
        out.append(item)
    return out


def _decorated(item: dict, law: dict, rule: dict | None, values: dict | None = None, kinds: dict | None = None) -> dict:
    """A part's row as the panel shows it: the part and the rule in its name, the code section and the rule's own
    quote (with where it is) in its detail, its law to group it by."""
    rule = rule or {}
    title = rule.get("title") if isinstance(rule.get("title"), str) else item["rule"] or "rule"
    sources = [s for s in rule.get("sources") or [] if isinstance(s, dict)]
    doc = lambda s: (law["documents"].get(s.get("file")) or {}).get("title") or s.get("file") or ""
    where = []
    for s in sources:
        lines = s.get("lines") if isinstance(s.get("lines"), list) else []
        section = law["section_of"](s.get("file"), s.get("page"), lines[0]) if law["section_of"] and lines else ""
        quote = " ".join(str(s.get("quote", "")).split())
        where.append({"section": section, "document": doc(s), "page": s.get("page"),
                      "quote": unbroken(quote, _quote_words(law)), "exact": quote,
                      "link": present.law_link(s.get("file"), s.get("page"), quote,
                                               (law.get("documents") or {}).get(s.get("file")),
                                               law.get("folder") or REPO)})
    first = where[0] if where else {"section": "", "document": "", "page": None, "quote": "", "exact": ""}
    citation = ", ".join(str(x) for x in (first["section"], first["document"],
                                          f"PDF p.{first['page']}" if first["page"] is not None else "") if x)
    # "Open the law": each section and page the quotes are on, once (at its first quote), the rule's own first (a
    # rule lists its own quote first: own_section.py); every quote keeps its own link
    cited = {}
    for w in where:
        if w["link"]:
            cited.setdefault(", ".join(str(x) for x in (w["section"], f"PDF p.{w['page']}") if x), w["link"])
    cited = list(cited.items())
    return {**item, "name": f"{item['name']} · {title}", "group": present.LAW_GROUP, "law": law["title"],
            "law_short": law["short"], "law_key": law["key"],
            # the book's words exactly (the permit sheets check them against the rulebook word for word); the
            # quotes shown below read as the architect reads them (unbroken)
            "code": {"section": first["section"], "quote": first["exact"]},
            "detail": {**item["detail"], "citation": citation,
                       **({"links": list(dict.fromkeys(u for _, u in cited)),
                           "cited": [{"citation": c, "link": u} for c, u in cited]} if cited else {}),
                       "quotes": [{"text": w["quote"], "section": w["section"], "link": w["link"], "where": ", ".join(
                           str(x) for x in (w["section"], w["document"],
                                            f"PDF p.{w['page']}" if w["page"] is not None else "") if x)}
                           for w in where],
                       # Gordium's readings that decide this rule (its own, and any another rule's also_decides gives
                       # it): one line each, in the detail only, never the status (GOD-184; rule_format.readings)
                       **({"readings": got} if (got := _readings_of(law, item.get("rule"), values, kinds)) else {})}}


def _holder_section(law: dict):
    """A rule's section as another rule's row names it: its first quote's (none where it can't be said)."""
    def section_of(r):
        s = next((x for x in r.get("sources") or [] if isinstance(x, dict) and x.get("file")), {})
        lines = s.get("lines") if isinstance(s.get("lines"), list) else []
        return (law["section_of"](s.get("file"), s.get("page"), lines[0])
                if law.get("section_of") and lines else None) or None
    return section_of


def _part_kinds(allowed: dict, rule: dict | None) -> dict:
    """What every fact a part's row reads is: the law's, and the rule's part's own measures (parts.yaml), so a `when`
    on the part's own measure is worked out on the row (review round 5: never undescribed, so shown on every row)."""
    from rule_format.rulebook import _kinds
    kind = (rule or {}).get("for_each")
    return _kinds(allowed, part_rules.measure_kinds(kind) if isinstance(kind, str) else None)


_READINGS: dict = {}            # id of a law's rules -> (the rules, {rule id: its readings}): read once per rulebook


def _readings_of(law: dict, rule_id, values: dict | None = None, kinds: dict | None = None) -> list[dict]:
    """The readings shown on a rule's row (rule_format.readings.on_rules), each {id, holder, kind, text}; another
    rule's reading names that rule's section (its first quote's), as a row's own cite does, and shows where the row's
    values don't rule out its `when` (readings.decides: a row without values shows it)."""
    rules = law.get("rules") or []
    with _READINGS_LOCK:
        got = _READINGS.get(id(rules))
        if got is None or got[0] is not rules:
            got = (rules, shown_readings.on_rules(rules, _holder_section(law)))
            _READINGS[id(rules)] = got
            while len(_READINGS) > 8:
                _READINGS.pop(next(iter(_READINGS)))
    return [{k: r[k] for k in ("id", "holder", "kind", "text")} for r in got[1].get(rule_id) or []
            if shown_readings.decides(r, values, kinds)]


_READINGS_LOCK = threading.Lock()


# a word a code book's PDF broke across two lines, as its quote keeps it ("mini- mum", "fire-resis- tance";
# "12.5- percent"), never a suspended hyphen ("1-inch- to 2-inch")
_BROKEN = re.compile(r"(?<![\w.])([A-Za-z0-9][\w.]*?)- (?!(?:to|and|or|nor|through)\b)([a-z]+)\b")
_GROUP = re.compile(r"\b([A-Z]{1,2})- (\d+)\b")   # an occupancy group broken at its hyphen ("Group R- 1": R-1)
_WORDS: dict = {}               # id of a law's rules -> (the rules, the words of their quotes): read once per rulebook
_WORDS_LOCK = threading.Lock()


def _quote_words(law: dict) -> frozenset:
    """Every word (lower case) the law's quotes write whole, and every pair of words they write joined by a hyphen
    ("retardant-treated" from "fire-retardant-treated"): what a word broken across a line is read against."""
    rules = law.get("rules") or []
    with _WORDS_LOCK:
        got = _WORDS.get(id(rules))
        if got is not None and got[0] is rules:
            return got[1]
    quotes = [str(s.get("quote", "")) for r in rules if isinstance(r, dict) for s in r.get("sources") or []
              if isinstance(s, dict)]
    words = frozenset(w.lower() for q in quotes for w in re.findall(r"(?<![\w-])[A-Za-z]+(?![\w-])", q)) | frozenset(
        f"{x}-{y}".lower() for q in quotes for c in re.findall(r"[A-Za-z]+(?:-[A-Za-z]+)+", q)   # each hyphenated pair
        for x, y in zip(c.split("-"), c.split("-")[1:]))                                         # the law writes whole
    with _WORDS_LOCK:
        _WORDS[id(rules)] = (rules, words)
        while len(_WORDS) > 8:
            _WORDS.pop(next(iter(_WORDS)))
    return words


def unbroken(text: str, words) -> str:
    """A quote as the architect reads it: a word the PDF broke at a line end ("mini- mum") joined where the law writes
    it whole elsewhere ("minimum"), a hyphenated word kept with its hyphen where the law writes it so elsewhere
    ("retardant-treated") or it starts with a figure ("12.5-percent"), and anything else left as the book prints it
    ("audi- torium", a word this book never writes whole): never a word made up. Display only: the rule's quote stays
    word for word as the book has it."""
    def join(m):
        whole, hyphened = m[1] + m[2], f"{m[1]}-{m[2]}"
        if whole.lower() in words and m[1].isalpha():
            return whole
        if hyphened.lower() in words or any(ch.isdigit() for ch in m[1]):
            return hyphened
        return m[0]
    return _GROUP.sub(r"\1-\2", _BROKEN.sub(join, text))


def _own_item(law: dict, item_id: str, name: str, status: str, reason: str, **more) -> dict:
    """An item of the law's that is no rule's row (waiting, rules refused, the interior drawing's problem)."""
    base = each_part._item(item_id, None, name, status, reason)
    return {**base, "group": present.LAW_GROUP, "law": law["title"], "law_short": law["short"], "law_key": law["key"],
            "code": None, **more}


FLAGS_WORDS = "Sections that call for a judgment Gordium doesn't raise yet: "


def _listed(missing: list[dict]) -> str:
    """Every section by name: the ones with requirements to check, then the ones calling for a judgment (flag)."""
    rules = "; ".join(f"{m['name']} ({m['section']})" for m in missing if m.get("label") != "flag")
    flags = "; ".join(f"{m['name']} ({m['section']})" for m in missing if m.get("label") == "flag")
    return ". ".join(x for x in (rules, FLAGS_WORDS + flags if flags else "") if x)


def _not_yet_items(law: dict) -> list[dict]:
    """The law's one needs-review line for the sections it has no rules for (none when every one has), or for a list
    of them that can't be read. One line in the panel; every section in its detail."""
    if law["coverage_problem"]:
        why = NO_COVERAGE.format(title=_book(law), why=law["coverage_problem"])
        return [_own_item(law, f"{law['short'].lower()}.{NOT_YET_ID}", "Not checked yet by Gordium: can't tell which "
                          "sections", present.REVIEW, why, open={"gordium": SECTIONS, "sections": None})]
    missing = law["not_checked_yet"]
    if not missing:
        return []
    first = ", ".join(f"{m['name']} ({m['section']})" for m in missing[:2])
    more = f" and {len(missing) - 2} more" if len(missing) > 2 else ""
    item = _own_item(law, f"{law['short'].lower()}.{NOT_YET_ID}", NOT_YET_NAME.format(first=first, more=more),
                     present.REVIEW, NOT_YET_WHY.format(title=_book(law), short=law.get("complies_words") or law["short"].lower(),
                                                        all=_listed(missing)))
    item["detail"]["citation"] = ", ".join(m["section"] for m in missing)
    item["open"] = {"gordium": SECTIONS, "sections": [m["section"] for m in missing]}   # for grouping: words only
    return [item]


def _book(law: dict) -> str:
    """The law's book from its title: "NY State Residential Code 2025" from "Egress (NY State Residential Code 2025)"."""
    t = law["title"]
    return t[t.index(" (") + 2:-1] if " (" in t and t.endswith(")") else t


def _waiting_item(law: dict) -> dict:
    why = (law.get("waiting_why") or WAITING_WHY) + (NOT_YET_WAITING.format(all=_listed(law["not_checked_yet"])) if law["not_checked_yet"] else "")
    if law["coverage_problem"]:
        why += ". " + NO_COVERAGE.format(title=_book(law), why=law["coverage_problem"])
    item = _own_item(law, f"{law['short'].lower()}.waiting", f"{law['short']}: {WAITING_WORDS}", present.NOT_CHECKED,
                     why, waiting=WAITING_REASON)
    # the sections, as the not-checked-yet line's detail gives them (the permit sheets print them from here)
    item["detail"]["citation"] = ", ".join(m["section"] for m in law["not_checked_yet"])
    return item


def add_to_view(view: dict, got: dict, place_name: str, zoning_title: str | None = None) -> None:
    """The laws' items into the panel's view: its items, groups, state and summary, and `sections`, one per law
    (zoning's first), each with its own state. The design's state is present.state over every item, so it is never
    kinder than any section's (a law waiting holds it at needs review)."""
    zoning = [i for i in view["items"] if i["group"] != present.LAW_GROUP]
    view["items"] = zoning + got["items"]
    # the most cautious of every item's and every law's own state (a law waiting counts as needs review)
    states = [present.state(view["items"])] + [present.REVIEW if s["state"] in (WAITING, present.NOT_CHECKED)
                                               else s["state"] for s in got["sections"]]
    view["state"] = min(states, key=[present.FAILS, present.REVIEW, present.COMPLIES].index)
    view["summary"] = present.summary(view["items"])
    # choice B (Ben, 2026-11-15): held at needs review only by a law still waiting (zoning complies, at least one law
    # waits, none fails or needs review), the headline is calm: grey, its words say why, no "?" mark. Only how the
    # headline looks: the state stays needs review, never a pass
    sections = [s["state"] for s in got["sections"]]
    view["waiting_only"] = (view["state"] == present.REVIEW and present.state(zoning) == present.COMPLIES
                            and WAITING in sections and all(s in (WAITING, present.COMPLIES) for s in sections))
    view["groups"] = present.grouped(view["items"])
    if got.get("room_use_readings"):              # the uses read from rooms' functions, each as the pane confirms it
        view["room_use_readings"] = got["room_use_readings"]
    # zoning not checked (no rulebook here, or left out in Setup): its one item's words, never a count of passes
    off = [i for i in zoning if i.get("code_not_checked")]
    view["sections"] = [{"key": "zoning", "title": zoning_title or f"Zoning ({place_name})",
                         "state": present.NOT_CHECKED if off and len(off) == len(zoning) else present.state(zoning),
                         "summary": off[0]["reason"] if off and len(off) == len(zoning) else present._summary(zoning)}] + [
        {k: s[k] for k in ("key", "title", "state", "summary")} for s in got["sections"]]
