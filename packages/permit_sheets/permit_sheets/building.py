"""What a Building Code building's permit sheets print (Europa's restaurant, an apartment building): the project data,
the occupant load of each room, the exits of each story, and the check's fails and needs-review items by chapter.
Plain code, no AI; display only. Every figure is one the check measured, a fact the architect stated, the check's own
row, or the occupant-load record the check keeps for each room (design_checker/occupant_load.py's OWN_LOAD): the
sheets work nothing out but rounding, and that never toward compliance (an occupant load rounds up to whole persons,
the way architects and examiners write it; a length never shorter). What isn't known says so: "not measured" or
"NEEDS REVIEW", never a number.

    is_building(got)        # the Building Code governs this check: its sheets are these (a house's stay as they were)
    project_data(got, project)  -> [(label, value, status)]
    occupant_loads(got)     -> [{story, rows: [...], total}]
    exits(got, loads)       -> [{story, cells...}]
    summary(got)            -> [{law, chapters: [...]}] the fails and needs-review items, by chapter
    schedule_wanted(got)    -> (bool, why): A-601 only where there are sleeping rooms or dwellings
"""

import ast
import math
import re
from collections import Counter

from design_checker import code_scope, egress, occupant_load, present
from design_checker.outline_areas import MANY_OUTSIDE, ONE_OUTSIDE, WITHHELD
from model_measurement.routes.floor import function_of
from rule_format import formula, parts as part_rules
from rule_format.rulebook import REPO, _kinds, load

from . import words
from .tables import _natural, code_rows
from .words import NOT_MEASURED, result_words, worst

BUILDING_CODE = "building_code"            # which_code's word for a building the Building Code governs
BC_KEY = "new_york/new_york_state_building"
NR = present.REVIEW


def is_building(got: dict) -> bool:
    """The Building Code governs this check (which_code, the check's own decision): the sheets are a building's."""
    return (got.get("which_code") or {}).get("code") == BUILDING_CODE


def _parts(got: dict) -> dict:
    return (got.get("measured") or {}).get("parts") or {}


def _building(got: dict) -> dict:
    b = (got.get("interior") or {}).get("building")
    return b if isinstance(b, dict) else {}


def persons(x: float) -> int:
    """An occupant load in whole persons, rounded up (never down: more occupants is the stricter reading). A value a
    float's last digit put over a whole number (3.0000000004) is that whole number."""
    return math.ceil(round(float(x), 6))


def feet(ft: float) -> str:
    """A route's length in feet and inches, to 1/8 in, rounded up (a longer route is the stricter reading)."""
    return words.length(float(ft) * 12, "up")


def _top_split(text: str, sep: str) -> list[str]:
    """`text` split at `sep` where it stands outside brackets and quotes only (a reason's asides stay whole)."""
    out, depth, quote, start, i = [], 0, False, 0, 0
    while i < len(text):
        ch = text[i]
        if ch == '"':
            quote = not quote
        elif ch in "([" and not quote:
            depth += 1
        elif ch in ")]" and not quote:
            depth = max(0, depth - 1)
        elif not depth and not quote and text.startswith(sep, i):
            out.append(text[start:i])
            start = i + len(sep)
            i = start
            continue
        i += 1
    return out + [text[start:]]


def short(text, room: int = 110) -> str:
    """The check's reason in about one printed line, never cut mid-sentence: whole where it fits, else its first
    clause (up to a "; " outside brackets), else that clause's first statement (up to a ": " outside brackets) with
    what it leads into where it only leads in ("the story's routes aren't measured: <why>"), else that whole clause,
    wrapped. Never an ellipsis, a cut word or an open bracket: the rest is in the workbook, at the line given."""
    t = " ".join(str(text or "").split())
    if len(t) <= room:
        return t
    first = _top_split(t, "; ")[0]
    if len(first) <= room:
        return first
    pieces = _top_split(first, ": ")
    head = pieces[0]
    if len(pieces) > 1 and (len(head.split()) < 6 or head.endswith(LEAD_INS)):
        head = ": ".join(pieces[:2])
    return head or first


# a statement that only says something isn't known, its cause after the colon: kept with that cause
LEAD_INS = ("aren't measured", "isn't measured", "isn't read", "aren't read", "isn't known", "isn't worked out")


# ---- A: project data --------------------------------------------------------------------------------------------------

GROUPS_ASKED = "not stated (Project details: Occupancy groups)"
CONSTRUCTION = "not stated (Project details: Construction type)"
SPRINKLERS = {"none": "none", "nfpa_13": "NFPA 13 throughout (903.3.1.1)", "nfpa_13r": "NFPA 13R (903.3.1.2)",
              "nfpa_13d": "NFPA 13D (903.3.1.3)"}


def _story_order(got: dict) -> list[dict]:
    """The stories the check read, lowest first (by their level's elevation where the description gives it)."""
    interior = got.get("interior") or {}
    elev = {lv.get("id"): lv.get("elevation") for key in ("all_levels", "levels") for lv in interior.get(key) or []
            if isinstance(lv, dict) and type(lv.get("elevation")) in (int, float)}
    stories = [s for s in _parts(got).get("story") or [] if isinstance(s, dict)]
    return sorted(stories, key=lambda s: (elev.get(s["id"]) is None, elev.get(s["id"]) or 0))


def project_data(got: dict, project: dict, schedule: tuple[bool, str]) -> list[tuple[str, str, str | None]]:
    """(label, value, status): what an examiner reads first. Stated facts say "stated"; measures say "measured"; an
    unknown one is NEEDS REVIEW."""
    b, wc = _building(got), got.get("which_code") or {}
    out = [("Project", project["title"], None)]
    if project.get("address"):
        out.append(("Address", project["address"], None))
    for law in got["laws"]:
        if law["key"] == BC_KEY:
            why = f": governs ({wc['why']})" if wc.get("why") else ""
            out.append(("Code", f"{wc.get('title') or law['title']}{why}", None))
        else:
            out.append(("Code", law["title"], None))
    if b.get("existing_building_work") is True:
        method = b.get("existing_building_method")
        out.append(("Work", "work on an existing building (stated)" + (
            f"; Existing Building Code method: {str(method).replace('_', ' ')} (stated)" if method else
            "; Existing Building Code method: not stated"), None if method else NR))
    elif b.get("existing_building_work") is False:
        out.append(("Work", "a new building (stated)", None))
    else:
        out.append(("Work", "new or existing: not stated", NR))
    groups = b.get("occupancy_groups")
    out.append(("Occupancy groups", ", ".join(groups) + " (stated)" if isinstance(groups, list) and groups
                else GROUPS_ASKED, None if isinstance(groups, list) and groups else NR))
    # stated only as one of 602's types (code_scope.CONSTRUCTION_TYPES); anything else is never shown as one (B2)
    kind = b.get("construction_type")
    stated = f"Type {kind} (stated)" if kind in code_scope.CONSTRUCTION_TYPES else \
        "more than one type (stated)" if kind == code_scope.CONSTRUCTION_MIXED else None
    out.append(("Construction type", stated or CONSTRUCTION, None if stated else NR))
    sp = b.get("sprinkler_system")
    out.append(("Sprinkler system", (SPRINKLERS.get(sp, str(sp)) + " (stated)") if sp else "not stated",
                None if sp else NR))
    stories = _story_order(got)
    out.append(("Stories", f"{len(stories)} read as stories by the check: " + ", ".join(s.get("name") or s["id"]
                                                                                       for s in stories)
                if stories else "no story read", None if stories else NR))
    areas, unmeasured = [], {}       # the stories not measured, together by the check's reason (GOD-173: a room
    for s in stories:                # outside the outline; most often one reason for every story), each said once
        a = (s.get("measures") or {}).get("story_gross_floor_area")
        if type(a) in (int, float):
            areas.append(f"{s.get('name')} {words.area(a, 'up')} (measured)")
            continue
        why = (s.get("not_measured") or {}).get("story_gross_floor_area") or ""
        if why not in unmeasured:
            unmeasured[why] = []
            areas.append((why,))     # its place, filled below
        unmeasured[why].append(s.get("name") or s["id"])
    areas = [f"{', '.join(unmeasured[a[0]])} not measured" + (f" ({a[0]})" if a[0] else "") if isinstance(a, tuple)
             else a for a in areas]
    if areas:
        out.append(("Gross floor area", "; ".join(areas), NR if unmeasured else None))
    wanted, why = schedule
    out.append(("Sheets", "G-001 code analysis; LS-101 life-safety plans" + ("; A-601 escape-window schedule" if wanted
                                                                         else f". No A-601 escape-window schedule: {why}"),
                None))
    return out


# ---- B: occupant loads ------------------------------------------------------------------------------------------------

FACTORS = REPO / "regulations/jurisdictions" / BC_KEY / egress.OCCUPANT_LOAD_FACTORS


def _factors() -> dict:
    return load(FACTORS)["functions"] if FACTORS.exists() else {}


def function_words(fn, entry: dict | None) -> str:
    """A function as Table 1004.5 words it (the row's own words, its factor taken off), else its id."""
    q = " ".join(str(((entry or {}).get("source") or {}).get("quote") or "").split())
    q = re.sub(r"\s*(\d[\d,]*\s+(gross|net)|See Section.*)$", "", q, flags=re.I).strip()
    return q or (str(fn).replace("_", " ") if fn else "")


# the check's own words for a space that holds no occupant load of its own (an exit, a closet or toilet with no
# function; a vestibule, by its function: occupant_load.py), each matched from its start. The check holds an exit's
# load at none only where it states no function (an exit stating one is a clash: which it is isn't known), so the
# first two count only for a room that states none
NONE_IF_NO_FUNCTION = (re.compile(re.escape(occupant_load.IS_EXIT.split(":")[0])),
                       re.compile("an? [a-z ]+" + re.escape(occupant_load.NO_LOAD.split("{use}")[1].split(" (")[0])))
VESTIBULE = re.compile(re.escape(occupant_load.VESTIBULE_LOAD.split(",")[0]))
CLASH = "it is itself an exit, yet states a function: which it is isn't known, so its load isn't either"
STORY_READ = " as Gordium counts it (its reading, to confirm)"
LOWER = ("{low} by Table 1004.5 from the room's own area; {high} with the story's share of corridors, stairs and walls "
         "added (a gross factor). The higher is shown: confirm which applies")
# the higher reading is 1004.5.1's increased load (one occupant per 7 sq ft), which the building doesn't rule out
INCREASED = ("{low} by Table 1004.5 ({area} / {factor}); {high} at one occupant per 7 sq ft, the increased load "
             "1004.5.1 allows, which the building doesn't rule out. The higher is shown: where the design takes no "
             "increase, mark Gordium: Occupant load increased: No, and the load is {low}")
# a gross factor: with the increase ruled out the check grosses the room up by the story's share of corridors, stairs
# and walls (occupant_load._give), so its load is then at least {low}: never named as {low} (merge train 9, round 2)
INCREASED_GROSS = ("{low} by Table 1004.5 from the room's own area ({area} / {factor}); {high} at one occupant per 7 sq "
                   "ft, the increased load 1004.5.1 allows, which the building doesn't rule out. The higher is shown: "
                   "where the design takes no increase, mark Gordium: Occupant load increased: No, and the check works "
                   "the load out again, the room grossed up by the story's share of corridors, stairs and walls (at "
                   "least {low})")
# a room whose story's routes aren't measured (its own-load record): with the increase ruled out the check still gives
# only its own load, others passing through it not added (1004.2), never "the load is" (merge train 9, round 3)
INCREASED_OWN = ("{low} by Table 1004.5 from the room's own area ({area} / {factor}); {high} at one occupant per 7 sq "
                 "ft, the increased load 1004.5.1 allows, which the building doesn't rule out. The higher is shown: "
                 "where the design takes no increase, mark Gordium: Occupant load increased: No; its own load is then "
                 "at least {low}, and anyone whose way out passes through it would add (1004.2)")
# the higher reading is 1004.5.1's increase averaged over the story (open, GOD-201, review round 2 of #677): the
# story's floor at 7 less the other rooms at their Table 1004.5 loads (occupant_load FLOOR_AVERAGED)
INCREASED_AVERAGED = ("{low} by Table 1004.5 from the room's own area ({area} / {factor}); up to {high} at one occupant "
                      "per 7 sq ft of the story's floor less the other rooms at their Table 1004.5 loads: 1004.5.1's "
                      "increased load, which the building doesn't rule out, were it averaged over the story (still "
                      "open). The higher is shown: where the design takes no increase, mark Gordium: Occupant load "
                      "increased: No, and the check works the load out again (at least {low})")
# the same where the building states it takes the increase: never asked again (review round 3 of #677)
INCREASED_AVERAGED_TAKEN = ("{low} by Table 1004.5 from the room's own area ({area} / {factor}); up to {high} at one "
                            "occupant per 7 sq ft of the story's floor less the other rooms at their Table 1004.5 "
                            "loads: 1004.5.1's increased load, which the building states it takes, were it averaged "
                            "over the story (still open). The higher is shown")
SEVEN = "at 1 per 7 sq ft"


def _gross(story: dict):
    """The story's gross floor area the occupant loads were worked from: its measure, or the outline's figure the check
    withheld from the rules (outline_areas.WITHHELD, GOD-173: a room outside the outline or not read), which the
    loads still read."""
    got = (story.get("measures") or {}).get("story_gross_floor_area")
    return got if got is not None else ((story.get("more") or {}).get(WITHHELD) or {}).get("story_gross_floor_area")


def _increased(hi_value: float, area) -> bool:
    """Whether the higher reading is 1004.5.1's one occupant per 7 sq ft of the room's area (occupant_load._give:
    the upper reading is at least area / 7 where the increase isn't ruled out)."""
    return type(area) in (int, float) and area > 0 and abs(hi_value - area / 7) < 1e-6 * max(1.0, hi_value)


def _two(lo_value, hi_value, area, factor, basis, own: bool = False, averaged: bool = False,
         taken: bool = False) -> dict:
    """Two readings of a load: the higher shown, said which it is, and NEEDS REVIEW (the check doesn't say which).
    `averaged`: the higher is the increase averaged over the story (the check's FLOOR_AVERAGED words beside it)."""
    lo, hi = persons(lo_value), persons(hi_value)
    if lo == hi:
        return {"load": hi, "low": lo, "footnote": None, "seven": False, "status": None}
    if averaged:   # (what the story's sum adds of it: its own area at 7, never the story's floor again, which every
        # averaged room's most takes in: the story's own figure bounds them all; review round 2 of #677)
        alone = persons(max(lo_value, area / 7)) if type(area) in (int, float) and area > 0 else lo
        return {"load": hi, "low": lo, "seven": True, "status": NR, "sum_load": alone,
                "footnote": (INCREASED_AVERAGED_TAKEN if taken else INCREASED_AVERAGED).format(
                    low=lo, high=hi, area=words_area(area), factor=f"{factor:g} {basis}" if factor else "its factor")}
    seven = _increased(hi_value, area)
    said = INCREASED_OWN if own else INCREASED_GROSS if basis == "gross" else INCREASED
    words = said.format(low=lo, high=hi, area=words_area(area), factor=f"{factor:g} {basis}" if factor else
                        "its factor") if seven else LOWER.format(low=lo, high=hi)
    return {"load": hi, "low": lo, "footnote": words, "seven": seven, "status": NR}


def words_area(area) -> str:
    return words.area(area, "up") if type(area) in (int, float) else "its area"
LOWER_ONLY = "at least {low} from its own area; its grossed-up reading needs the story's gross area, not measured"
# a room whose most at 1004.5.1's increase, averaged over the story, waits on a floor not known (review round 4 of #677)
FLOOR_LOWER = ("at least {low} from {whose}; its most at 1004.5.1's increase, were it averaged over the story, "
               "needs the story's floor, which isn't known")
FLOOR_LOWER_HEAD = FLOOR_LOWER.split("{whose}")[1]   # (how the overlap's override tells it: review round 5 of #677)
# a gross room overlapping another (GOD-194): its least is its area less the floor it shares, and no share is worked out
OVERLAP_LOWER = "at least {low} from {whose}; its grossed-up reading isn't worked out: the story's rooms overlap"
OWN_UNKNOWN = "its own load only: anyone whose way out passes through it would add (1004.2), and who isn't known"
OWN_ONLY = ("its own load only: anyone whose way out passes through it would add (1004.2), and the story's routes "
            "aren't measured")


def room_load(p: dict, function=None, entry: dict | None = None) -> dict:
    """One space's occupant load as the sheets print it: {load, low, at_least, own, footnote, note, status}. `load` is
    whole persons, the cautious (higher) reading, from the check's measure or its two readings; from its own-load
    record it is the room's own load only (`own`: others whose way out passes through it would add, so NEEDS REVIEW);
    None where the check gives none (NEEDS REVIEW, with its first clause). `low` is what the load can't be less than
    (the lower reading), for a story's "at least". `function`: the room's stated Table 1004.5 function, if any."""
    m, nm, more = p.get("measures") or {}, p.get("not_measured") or {}, p.get("more") or {}
    r = _room_load(p, function, m, nm, more, entry or {})
    _passed_own(r, more, _averaged(p)["averaged"])
    least = more.get(occupant_load.LEAST)          # a room overlapping another: the floor it shares may be the other's
    if type(least) in (int, float):                # (GOD-194 review rounds 1, 2: never added twice, nor as a passer)
        for key in ("low", "sum_low"):
            if r.get(key) is not None:
                r[key] = min(r[key], persons(least))
        if r.get("low") is None and r.get("load") is None:   # a gross room with no share: its least still counts
            r["low"] = persons(least)                        # toward the story's "at least" (review round 3)
        if FLOOR_LOWER_HEAD in r.get("note", "") and r.get("at_least") is not None:
            # a net room is never grossed up: its most still waits on the story's floor, its least is what it
            # doesn't share (review round 5 of #677)
            r["at_least"] = min(r["at_least"], persons(least))
            r["note"] = FLOOR_LOWER.format(low=r["at_least"], whose="its area less the floor its outline shares "
                                           "with another room's")
        elif r.get("note", "").startswith("at least") and r.get("at_least") is not None:
            r["note"] = OVERLAP_LOWER.format(low=r["at_least"], whose="its area less the floor its outline shares "
                                             "with another room's")   # (round 3: the overlap, not the story's area)
    whole = _plain(nm.get("space_occupant_load") or "")
    r["cut"] = bool(r["note"]) and r["note"] not in (whole, OWN_ONLY, OWN_UNKNOWN, CLASH, NOT_MEASURED) and \
        not r["note"].startswith("at least")                                 # a note shorter than the check's reason: the sheet points on
    return r


def _averaged(p) -> dict:
    """Whether a room's higher reading is the increase averaged over the story (the check's words beside it), and
    whether the building states it takes the increase (those words then never ask it: review round 3 of #677)."""
    said = (p.get("rests_on") or {}).get("space_occupant_load") or ""
    return {"averaged": occupant_load.FLOOR_AVERAGED_QUESTION in said,
            "taken": occupant_load.FLOOR_AVERAGED_QUESTION in said and "Occupant load increased" not in said}


def _room_load(p, function, m, nm, more, entry) -> dict:
    v = m.get("space_occupant_load")
    if type(v) in (int, float) and type(v) is not bool:
        return {"load": persons(v), "low": persons(v), "at_least": None, "footnote": None, "note": "",
                "status": None}
    readings = [r.get("value") for r in (p.get("readings") or {}).get("space_occupant_load") or []]
    if readings and not all(type(v) in (int, float) for v in readings):      # a reading not a number: not known
        return {"load": None, "low": None, "at_least": None, "footnote": None, "note": NOT_MEASURED, "status": NR}
    if readings:
        two = _two(min(readings), max(readings), m.get("space_floor_area"), entry.get("factor"), entry.get("area"),
                   **_averaged(p))
        return {**two, "at_least": None, "note": ""}
    own = more.get(occupant_load.OWN_LOAD)
    why = nm.get("space_occupant_load") or ""
    if isinstance(own, dict) and type(own.get("lower")) in (int, float):
        lo = persons(own["lower"])
        if type(own.get("upper")) in (int, float):
            two = _two(own["lower"], own["upper"], own.get("area_sf"), own.get("factor"), own.get("area_basis"),
                       own=True, **_averaged(p))
            return {**two, "at_least": None, "own": True, "note": OWN_ONLY, "status": NR}
        return {"load": None, "low": lo, "at_least": lo, "footnote": None, "status": NR,
                "note": FLOOR_LOWER.format(low=lo, whose="its own area") if occupant_load.DOOR_FLOOR_PHRASE in why
                else LOWER_ONLY.format(low=lo)}
    if function is not None and any(pat.match(why) for pat in NONE_IF_NO_FUNCTION):
        return {"load": None, "low": None, "at_least": None, "footnote": None, "note": CLASH, "status": NR}
    none_own = VESTIBULE.match(why) or any(pat.match(why) for pat in NONE_IF_NO_FUNCTION)
    if none_own and occupant_load.PASSED_UNKNOWN in why:
        # none of its own (a vestibule, an exit's room, a closet or toilet with no function), but others may pass
        # through it and who isn't known (1004.2): its own load only, as the check says the sum isn't worked out
        # (rounds 3 and 4 of the review of #598)
        return {"load": 0, "low": 0, "at_least": None, "footnote": None, "own": True, "status": NR,
                "note": OWN_ONLY if "routes aren't measured" in why else OWN_UNKNOWN}
    if VESTIBULE.match(why) or any(pat.match(why) for pat in NONE_IF_NO_FUNCTION):
        return {"load": 0, "low": 0, "at_least": None, "footnote": None,
                "note": short(_plain(why).split(", so a rule")[0], 100), "status": None}
    return {"load": None, "low": None, "at_least": None, "footnote": None,
            "note": short(_plain(why) or NOT_MEASURED, 100), "status": NR}


# a room others pass through (1004.2, GOD-130): its printed load is the sum with theirs; its own load is what a story's
# sum of its rooms adds (review round 1 of #598, finding 1: the sum added the passers twice)
PASSED = ("{load} with the rooms whose egress passes through it (1004.2, their loads added to its own); its own: {own}")
# two readings because who passes differs: those who must, those who may
PASSED_TWO = ("{low} with the rooms whose every way out passes through it, {high} with every room whose way out may "
              "(1004.2, their loads added to its own); its own: {own}")
# two readings with the same rooms passing: the loads' own two readings differ (1004.5.1's increased load not ruled
# out, or a gross factor's share of the story), never who passes (review round 2 of #598, finding 2)
PASSED_READ = ("{low} to {high} with the rooms whose egress passes through it (1004.2, their loads added to its own), "
               "the higher at one occupant per 7 sq ft where 1004.5.1's increase isn't ruled out, or grossed up by the "
               "story's corridors, stairs and walls; its own: {own}")
# the higher where it is 1004.5.1's increase averaged over the story (GOD-201, review of #677's merge with GOD-190)
# (said as the larger of the two: where the rooms and the floor outside them at 7 give more, that is the higher,
# skeptic B of the merge's review)
PASSED_AVERAGED = ("; whether 1004.5.1's increase may be averaged over the story is still open, so the higher is at "
                   "least the story's whole floor at one occupant per 7 sq ft less the rooms it doesn't serve at their "
                   "Table 1004.5 loads")


def _passed_own(r: dict, more: dict, averaged: bool = False) -> None:
    """A room whose load is 1004.2's sum with the rooms passing through it (occupant_load.PASSED_OWN in `more`): the
    footnote says so and gives its own load (both its readings where they differ), and `sum_load` and `sum_low` are
    its own, which the story's total and its "at least" add (each passer is a row of its own). Where the sum isn't
    worked out, its own load still counts toward the story's "at least" (review round 2 of #598, finding 3)."""
    mine = more.get(occupant_load.PASSED_OWN)
    if not isinstance(mine, dict) or type(mine.get("lower")) not in (int, float):
        return
    lo = persons(mine["lower"])
    r["sum_low"] = lo
    if r.get("load") is None:
        return
    hi = persons(mine["upper"]) if type(mine.get("upper")) in (int, float) else lo
    own = str(hi) if hi == lo else f"{lo} to {hi}"
    r["sum_load"] = hi
    who = mine.get("who") is not False      # (the checker's own test, exit rooms left out: round 3 of #598; unsaid:
    #                                         the wording that names who passes, as before)
    r["footnote"] = (PASSED.format(load=r["load"], own=own) if r["low"] == r["load"] else
                     PASSED_TWO.format(low=r["low"], high=r["load"], own=own) if who else
                     PASSED_READ.format(low=r["low"], high=r["load"], own=own))
    if averaged and r["low"] != r["load"]:
        r["footnote"] += PASSED_AVERAGED
    r["seven"] = False                   # (the load is a sum: 1004.5.1's marker is said in the words, never on the sum)


# a bracket that names the rooms a reason is about, never an aside: the rooms outside a story's outline (GOD-173,
# outline_areas: "a room or enclosed space (k2) lies ..."), kept so the sheet names them as the check does
NAMING = (ONE_OUTSIDE, MANY_OUTSIDE)


def _plain(why: str) -> str:
    """The check's reason with its asides in brackets taken out, so its one line says why (never cut mid-aside). A
    bracket naming the rooms it is about (NAMING) is no aside and stays whole, the brackets in a room's own name too
    (the Revit reader's "An enclosed area on L1 has no Room (12.0 sq ft, ...)": review of #634's sheet note)."""
    text = " ".join(str(why or "").split())
    kept = re.compile("(?:" + "|".join(map(re.escape, NAMING)) + r") \((?:[^()]|\([^()]*\))*\)")
    out, at = [], 0
    for m in kept.finditer(text):
        out += [re.sub(r" \([^()]*\)", "", text[at:m.start()]), m.group(0)]
        at = m.end()
    return "".join(out + [re.sub(r" \([^()]*\)", "", text[at:])])


def load_words(r: dict) -> str:
    if r["load"] is not None:
        at = f" {SEVEN}" if r.get("seven") else ""
        return (f"{r['load']}{at} own: NEEDS REVIEW" if r.get("own") else
                f"{r['load']}{at}: NEEDS REVIEW" if r.get("status") else str(r["load"]))
    if r["at_least"] is not None:
        return f"at least {r['at_least']}: NEEDS REVIEW"
    return "NEEDS REVIEW"


def occupant_loads(got: dict) -> list[dict]:
    """Per story, lowest first: each space's row (room, area, function, factor, load) and the story's total: the
    check's own story figure where it gives one, rounded up, never less than the sum of the rooms' own loads (a room
    others pass through prints 1004.2's sum, but adds its own load only: each passer is a row of its own); where
    the check gives none, NEEDS REVIEW, with "at least" the sum of what the rooms' own loads can't be less than (each
    room's lower reading, rounded up), never a total the check didn't work out."""
    interior = got.get("interior") or {}
    rooms = {r.get("id"): r for r in interior.get("rooms") or [] if isinstance(r, dict)}
    table = _factors()
    spaces = [p for p in _parts(got).get("space") or [] if isinstance(p, dict)]
    out = []
    for s in _story_order(got):
        rows = []
        for p in [p for p in spaces if p.get("within") == s["id"]]:
            room = rooms.get(p["id"]) or {}
            # the Function read as the check reads it (floor.function_of: trimmed, any case), so a variant spelling
            # the check takes ("Residential") prints its Table 1004.5 row and factor too; a word not on the list is
            # printed as typed (#432 review round 4)
            fn = function_of(room)
            own = (p.get("more") or {}).get(occupant_load.OWN_LOAD) or {}
            entry = table.get(fn) if isinstance(fn, str) else None
            if entry is None:
                fn = room.get("function")
            factor, basis = (own.get("factor"), own.get("area_basis")) if own else \
                ((entry or {}).get("factor"), (entry or {}).get("area"))
            area = (p.get("measures") or {}).get("space_floor_area")
            row = room_load(p, fn, entry)
            # where whether the rooms overlap isn't read (or a room is on no story), occupant_load gives a gross room
            # no least at all, so no row says one (review rounds 4 to 6)
            lap = (s.get("more") or {}).get(occupant_load.ROOMS_OVERLAP)
            if isinstance(lap, dict) and lap and row.get("at_least") is not None and \
                    row.get("note") == LOWER_ONLY.format(low=row["at_least"]):   # (review round 4: a gross room
                row["note"] = OVERLAP_LOWER.format(low=row["at_least"], whose="its own area")   # beside an overlap)
            rows.append({"id": p["id"], "name": p.get("name") or p["id"],
                         "area": words.area(area, "up") if type(area) in (int, float) else NOT_MEASURED,
                         "function": function_words(fn, entry) + (" (stated)" if fn else "") if fn else
                         "not stated",
                         "factor": f"{factor:g} {basis}" if type(factor) in (int, float) and basis else "",
                         **row})
        sm, readings = (s.get("measures") or {}).get("story_occupant_load"), \
            [r.get("value") for r in (s.get("readings") or {}).get("story_occupant_load") or []]
        check = sm if type(sm) in (int, float) and type(sm) is not bool else (max(readings) if readings and all(
            type(v) in (int, float) for v in readings) else None)
        if check is not None:
            own = persons(check)
            # each room's own load (GOD-130: a room others pass through prints 1004.2's sum, and its own load is what
            # the story adds, never the sum, which already holds the rooms passing through it)
            total, status = max(own, sum(r.get("sum_load", r["load"]) or 0 for r in rows)), None
            # Gordium's reading of the story's count (occupant_load._give_story: net-factor rooms beside a gross use,
            # or two gross factors), to confirm, as the check says it (review rounds 5 and 6 of #602), never the law's
            read = bool((s.get("rests_on") or {}).get("story_occupant_load")) if isinstance(
                s.get("rests_on"), dict) else False
            if total > own:                 # the rooms' printed loads add to more: theirs, the check's beside it
                words_ = f"{total} (its rooms' loads, each rounded up; the check's own figure: {own}" + \
                    (STORY_READ if read else "") + ")"
            else:
                two = len(readings) > 1 and min(readings) != max(readings)
                seven = two and _increased(max(readings), _gross(s))
                words_ = str(total) + (STORY_READ if read else "") + (
                                       f" (the higher of the check's two readings, {persons(min(readings))} and "
                                       f"{own}" + (": one occupant per 7 sq ft, 1004.5.1's increased load, which "
                                                   "the building doesn't rule out" if seven else "") + ")"
                                       if two else "") + (": NEEDS REVIEW" if two else "")
                status = NR if two else None
            if any(r["status"] for r in rows):     # a room's load is a reading to confirm: so is the story's
                status = NR
                words_ += "" if words_.endswith("NEEDS REVIEW") else ": NEEDS REVIEW"
        else:
            least = sum(r.get("sum_low", r["low"]) for r in rows if r.get("sum_low", r["low"]) is not None)
            if isinstance((s.get("more") or {}).get(occupant_load.ROOMS_OVERLAP), str) or \
                    (s.get("more") or {}).get(occupant_load.ROOMS_ON_NO_STORY):
                least = None        # whether its rooms overlap isn't read: their outlines may share floor (GOD-194)
            total, status = None, NR
            words_ = (f"at least {least}: NEEDS REVIEW" if least else "NEEDS REVIEW")
        out.append({"story": s, "rows": rows, "total": total, "total_words": words_ or str(total),
                    "status": status, "why": (s.get("not_measured") or {}).get("story_occupant_load") or ""})
    return out


# ---- C: exits per story ----------------------------------------------------------------------------------------------

COLUMNS = {     # a column: the measure it shows (on the story, else its spaces), and the sections whose rows decide it
    "exits": ("story_exit_count", None, re.compile(r"^(1006\.3|804\.5)")),
    "travel": ("egress_travel_distance", None, re.compile(r"^1017\.2")),
    # Table 1006.2.1 and 1006.2.1 itself only: 1006.2.1.1 (three exits from 501) is about exits, not the common path
    "common": ("common_path_of_travel", "space_common_path", re.compile(r"^1006\.2\.1$")),
    "width": (None, None, re.compile(r"^(1005\.3|1005\.1)")),
}


def sampled_common(part: dict, measure: str) -> str | None:
    """A sampled common path the rules read only as the most it can be (GOD-152), in words: "at most X (sampled Y)",
    or "Y sampled, not proved" where nothing bounds it; None where no figure was sampled."""
    shown = (part.get("more") or {}).get(measure)
    fig = shown.get("figure") if isinstance(shown, dict) else None
    if type(fig) not in (int, float) or not isinstance(shown.get("proved"), dict):
        return None             # withheld for another reason (exits joined, merging below, untraced): not a figure
    most = ((part.get("bounds") or {}).get(measure) or {}).get("at_most")
    if type(most) in (int, float):
        return f"at most {feet(most)} (sampled {feet(fig)})"
    return f"{feet(fig)} sampled, not proved"


def _section(x: dict) -> str:
    return ((x["item"].get("code") or {}).get("section") or "").replace("Table ", "")


def _items_for(got: dict, story_id: str, space_ids: set, prefixes) -> list[dict]:
    """The check's items (not "not applicable") of these sections about this story, its spaces, or the building."""
    out = []
    for law in got["laws"]:
        for x in law["items"]:
            if x["status"] == present.NOT_APPLICABLE or not prefixes.match(_section(x)):
                continue
            part = x["item"].get("part") or {}
            if part.get("id") in (None, story_id) or part.get("id") in space_ids:
                out.append(x)
    return out


def limit_of(rule: dict | None, measure: str, values: dict, kind: str) -> float | None:
    """The limit a rule sets on `measure`, worked out from the rule's own formula with the part's values (as
    words.required_and_proposed does for G-001's Required): None where a value it needs isn't given."""
    check = (rule or {}).get("check")
    if not isinstance(check, str):
        return None
    try:
        tree = ast.parse(check, mode="eval")
    except SyntaxError:
        return None
    kinds = _kinds({}, part_rules.measure_kinds(kind))
    node = tree.body
    # only a rule that is one comparison of this measure with its limit: a limit inside an "or" (Table 1006.2.1's
    # 125 ft for a sprinklered space of 20 or fewer, beside "two exits") isn't the part's limit, and printing it beside
    # the measured value would read as the reason for a result it isn't
    if (isinstance(node, ast.Compare) and isinstance(node.left, ast.Name) and node.left.id == measure
            and len(node.ops) == 1 and isinstance(node.ops[0], (ast.GtE, ast.LtE, ast.Gt, ast.Lt))):
        try:
            v = formula.evaluate(ast.unparse(node.comparators[0]), values, kinds)
        except Exception:
            return None
        return v if type(v) in (int, float) and type(v) is not bool else None
    return None


def exits(got: dict, loads: list[dict]) -> list[dict]:
    """Per story: its occupant load (table B's total), and for exits, travel distance, common path and the exit
    doors' widths: what the check measured, the limit where the rule's formula gives one from the row's values, and
    the result: the most cautious of the check's rows of those sections (none: NEEDS REVIEW, never complies)."""
    parts = _parts(got)
    doors = [d for d in parts.get("means_of_egress_door") or [] if isinstance(d, dict)]
    out = []
    for entry in loads:
        s = entry["story"]
        spaces = {p["id"] for p in parts.get("space") or [] if isinstance(p, dict) and p.get("within") == s["id"]}
        row = {"story": s.get("name") or s["id"], "load": entry["total_words"], "load_status": entry["status"]}
        for col, (measure, space_measure, prefixes) in COLUMNS.items():
            xs = _items_for(got, s["id"], spaces, prefixes)
            status = worst(x["status"] for x in xs) if xs else NR
            sections = sorted({_section(x) for x in xs}, key=_natural)
            v = (s.get("measures") or {}).get(measure) if measure else None
            limits = set()
            for x in xs:
                if x["row"] is None:
                    continue
                kind = (x["item"].get("part") or {}).get("part") or "story"
                for m in filter(None, (measure, space_measure)):
                    lim = limit_of(x["rule"], m, x["row"].get("values") or {}, kind)
                    if lim is not None:
                        limits.add(lim)
            if col == "exits":
                have = f"{int(v)} provided" if type(v) in (int, float) else NOT_MEASURED
                need = [f"{math.ceil(lim)} required" for lim in sorted(limits)]          # a minimum, rounded up
            elif col in ("travel", "common"):
                have = feet(v) if type(v) in (int, float) else NOT_MEASURED
                if col == "common" and have == NOT_MEASURED:
                    have = sampled_common(s, measure) or NOT_MEASURED
                need = [f"{words.length(float(lim) * 12, 'down')} max" for lim in sorted(limits)]  # a max, down
            else:
                mine = [d for d in doors if d.get("within") == s["id"]
                        and (d.get("measures") or {}).get("moe_door_exit") is True]
                have = "; ".join(f"{_door_name(d)} {words.length(d['measures']['moe_door_clear_width'], 'down')} clear"
                                 if type((d.get("measures") or {}).get("moe_door_clear_width")) in (int, float)
                                 else f"{_door_name(d)} not measured" for d in mine) or "no exit door read"
                need = []
            if need:
                limit = " or ".join(dict.fromkeys(need))
            elif col == "width":
                limit = "capacity: a person's check (1005.3)" if xs else ""
            else:
                limit = ""
            if have == NOT_MEASURED and col != "width":
                limit = ""                          # nothing measured: no limit beside it to read as a comparison
            shown = ", ".join(sections[:3]) + (f" and {len(sections) - 3} more" if len(sections) > 3 else "")
            # which rule gives the result (the worst one's title), so a result is never read as the figure's alone
            deciding = list(dict.fromkeys((x["rule"] or {}).get("title") or x["item"].get("name") or ""
                                          for x in xs if x["status"] == status))
            row[col] = {"have": have, "limit": limit, "status": status, "result": result_words(status),
                        "sections": shown or "no rule of the check",
                        "deciding": (deciding[0] + (f" and {len(deciding) - 1} more" if len(deciding) > 1 else ""))
                        if deciding else ""}
        out.append(row)
    return out


def _door_name(d: dict) -> str:
    name = d.get("name") or d.get("id")
    m = re.search(r"\((\w+)\)\s*$", str(name))
    return f"Door {m.group(1)}" if m else str(name)


# ---- D: fails and needs review, by chapter ---------------------------------------------------------------------------

PERSON = "A person checks this (Gordium doesn't decide it)"


def _chapter(x: dict, law: dict) -> tuple[str, str]:
    """(chapter number or appendix, its title) from where the check places the item in its code (in_code), else
    from its code section's number."""
    where = x["item"].get("in_code") or {}
    if where.get("chapter"):
        title = " ".join(str(where.get("chapter_title") or "").split())
        return str(where["chapter"]), title[:1].upper() + title[1:].lower()
    sec = _section(x)
    m = re.match(r"([A-Z]{1,2})\d", sec)
    if m:
        return f"Appendix {m.group(1)}", ""
    m = re.match(r"(\d+)", sec)
    if m:
        n = m.group(1)
        return (n[:-2] if len(n) >= 3 else n), ""
    return "General", ""


def one_line(x: dict) -> str:
    """Why an item isn't settled, in one printed line: what Gordium couldn't read (its open measures), else the
    first clause of its reason with the part's own name taken off."""
    item = x["item"]
    open_ = (item.get("open") or {}).get("measures") or []
    if open_:
        names = list(dict.fromkeys(" ".join(str(m).split(" (")[0].split()) for m in open_))
        return "not known yet: " + ", ".join(names[:4]) + (f" and {len(names) - 4} more" if len(names) > 4 else "")
    text = short(_own_reason(item) or "Gordium couldn't decide it", 120)
    # the reading or statement a fail's figures stand on (each_part.line says it beside the line): a fail under every
    # group of a building of two or more groups (#423) says it after its long reason, which short() cuts, so said
    # here, never a fail on a reading read as certain (merge train 9, round 2). A fail's line is its own row's; a
    # review line stands for many rows, so it never carries one part's reading (round 3)
    if x.get("status") != present.FAILS:
        return text
    row = x.get("row") or {}
    said = [str(c) for key in ("confirm", "architect_stated", "rests_on") for c in row.get(key) or []]
    said = [s for s in dict.fromkeys(said) if s not in text]
    return f"{text} ({'; '.join(said)})" if said else text


def _own_reason(item: dict) -> str:
    """The item's reason with the part's own name taken off ("1st floor › Office (3): <why>" -> "<why>")."""
    reason = " ".join(str(item.get("reason") or "").split())
    element = " ".join(str(item.get("element") or "").split())
    if element and reason.startswith(element + ": "):
        reason = reason[len(element) + 2:]
    return reason


def _spans(lines: list[int]) -> str:
    from .sheets import _spans as spans
    return spans(lines)


def summary(got: dict) -> list[dict]:
    """Per law, per chapter (in the code's order): its counts; each failing rule on its own line; each section
    needing review on one line (its count, its parts, the commonest one-line reason, the workbook rows); and the
    sections a person checks (Gordium doesn't decide them), listed. The not-checked-yet line is the sheet's own."""
    from .sheets import not_checked_yet
    rows = code_rows(got)
    by_id = {r["Item id"]: r for r in rows}
    out = []
    for law in got["laws"]:
        chapters: dict = {}
        for x in law["items"]:
            r = by_id[x["item"]["id"]]
            if not_checked_yet(r) != [] or x["status"] == present.NOT_APPLICABLE:
                continue
            num, title = _chapter(x, law)
            ch = chapters.setdefault(num, {"number": num, "title": title, "fails": [], "review": {}, "person": {},
                                           "counts": Counter()})
            ch["title"] = ch["title"] or title
            ch["counts"][x["status"]] += 1
            if x["status"] == present.FAILS:
                ch["fails"].append((x, r))
            elif x["status"] == NR and _own_reason(x["item"]).startswith(PERSON):   # (a part's row too: #423)
                ch["person"].setdefault(_section(x) or "(no section)", []).append(r["Line"])
            elif x["status"] in (NR, present.NOT_CHECKED):
                key = (_section(x), x["status"])
                ch["review"].setdefault(key, []).append((x, r))
        laws_ch = []
        for num in sorted(chapters, key=lambda n: _natural(n if n[0].isdigit() else "~" + n)):
            ch = chapters[num]
            review = []
            for (sec, status), xs in sorted(ch["review"].items(), key=lambda kv: _natural(kv[0][0])):
                why = Counter(one_line(x) for x, _ in xs).most_common(1)[0][0]
                names = list(dict.fromkeys(" ".join(str(x["item"].get("element") or x["item"].get("name") or "")
                                                    .split()) for x, _ in xs))
                rules = list(dict.fromkeys((x["rule"] or {}).get("title") or r["Requirement"] or r["Item"]
                                           for x, r in xs))
                same = next((v for v in review if v["why"] == why and v["parts"] == names and v["status"] == status),
                            None)
                if same is not None:     # sections with the same parts and the same reason: one line (the stairs)
                    same["sections"].append(sec)
                    same["count"] += len(xs)
                    same["rules"] += [r for r in rules if r not in same["rules"]]
                    same["line_numbers"] += [r["Line"] for _, r in xs]
                    same["lines"] = _spans(same["line_numbers"])
                    continue
                review.append({"section": sec, "sections": [sec], "status": status, "count": len(xs), "rules": rules,
                               "parts": names, "why": why, "line_numbers": [r["Line"] for _, r in xs],
                               "lines": _spans([r["Line"] for _, r in xs])})
            laws_ch.append({"number": num, "title": ch["title"], "counts": ch["counts"], "fails": ch["fails"],
                            "review": review, "person": sorted(ch["person"], key=_natural),
                            "person_count": sum(len(v) for v in ch["person"].values()),
                            "person_lines": sorted(n for v in ch["person"].values() for n in v)})
        out.append({"law": law, "chapters": laws_ch})
    return out


# ---- A-601: only where there are sleeping rooms or dwellings ---------------------------------------------------------

RESIDENTIAL = ("R", "I")


def schedule_wanted(got: dict) -> tuple[bool, str]:
    """Whether a Building Code building's set carries the escape-window schedule: where any Room is (or may be: its
    sleeping mark not given) a sleeping room, the stated groups include R or I (sleeping) or aren't stated, or a
    story's dwelling units are measured. Else why not, with what still asks (the check's rows stay on G-001)."""
    interior, b = got.get("interior") or {}, _building(got)
    rooms = [r for r in interior.get("rooms") or [] if isinstance(r, dict)]
    groups = b.get("occupancy_groups")
    if any(r.get("sleeping") is not False for r in rooms):
        return True, ""
    if not (isinstance(groups, list) and groups) or any(str(g).startswith(RESIDENTIAL) for g in groups):
        return True, ""
    if any(type((s.get("measures") or {}).get("story_dwelling_units")) in (int, float)
           and s["measures"]["story_dwelling_units"] > 0 for s in _parts(got).get("story") or []):
        return True, ""
    why = (f"every Room says it is not a sleeping room, and the groups stated ({', '.join(groups)}) hold no sleeping "
           "rooms or dwellings")
    unknown = [p for p in _parts(got).get("sleeping_room") or [] if isinstance(p, dict)]
    if unknown:
        why += (f"; {len(unknown)} enclosed area group{'s' if len(unknown) != 1 else ''} with no Room may still hold "
                "one: their escape-opening rows (1031) are in the summary below, NEEDS REVIEW")
    return False, why
