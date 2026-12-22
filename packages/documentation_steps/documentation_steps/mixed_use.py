"""Step 03, Check mixed uses (2025 BCNYS Section 508): for each story with more than one group, the three ways the code
lets them share a building, each worked out in the open: accessory (508.2), nonseparated (508.3) and separated (508.4).
The architect picks one per story; the pick is kept in `Gordium: Mixed use` on Project Information. Plain arithmetic
on the code's tables: a figure that isn't known is asked, never guessed, and the frontage increase is taken as zero."""
import math
from collections import Counter, defaultdict
from functools import cache

from . import stated, tables
from .finding import ARCHITECT, FAIL, NEEDS, PASS

UL = math.inf
ACCESSORY, NONSEPARATED, SEPARATED = "accessory", "nonseparated", "separated"
APPROACHES = {ACCESSORY: ("Accessory", "508.2.3"), NONSEPARATED: ("Nonseparated", "508.3.2"), SEPARATED: ("Separated", "508.4.2")}
BUILDING = ("construction_type", "sprinkler_system", "stories_above_grade", "building_height_ft")
SETUP = {"construction_type": "Gordium: Construction type", "sprinkler_system": "Gordium: Sprinkler system",
         "stories_above_grade": "Gordium: Stories above grade plane"}
SHARE = 0.10                    # 508.2.3: accessory occupancies, at most 10 percent of the story
H_APART = ("H-2", "H-3", "H-4", "H-5")          # 508.2.4 and 508.3.3 exception 1: separated under 508.4 all the same


@cache
def _t() -> dict:
    return tables._read("heights_areas")


def quote(section: str) -> str:
    return _t()["quotes"][section]


def _cells(text: str) -> list:
    return [UL if c == "UL" else None if c == "NP" else int(c) for c in text.split()]


def _cell(table: str, row: str, column: str, ctype: str):
    """One cell; `None`: not permitted. A column the row doesn't have is the not-sprinklered one (the strictest)."""
    cols = _t()[table][row]
    return _cells(cols.get(column) or cols["NS"])[_t()["types"].index(ctype)]


def _height_row(g: str) -> list[str]:
    if g[0] in "ABEFMSU":
        return ["A, B, E, F, M, S, U"]
    if g in ("H-1", "H-2", "H-3", "H-5"):
        return ["H-1, H-2, H-3, H-5"]
    if g == "I-1":                  # which condition isn't asked here: the stricter of the two
        return ["I-1 Condition 1, I-3", "I-1 Condition 2, I-2"]
    return {"H-4": ["H-4"], "I-2": ["I-1 Condition 2, I-2"], "I-3": ["I-1 Condition 1, I-3"], "I-4": ["I-4"]}.get(g, ["R"])


def _stories_row(g: str) -> list[str]:
    return ["I-1 Condition 1", "I-1 Condition 2"] if g == "I-1" else [g]


def _system(g: str, b: dict) -> tuple[str, str | None]:
    """The column the building's sprinkler system gives Group `g` in Tables 504.3, 504.4 and 506.2 ("S" for NFPA 13), and
    why a person checks it, as the Building Code rulebook does: a column a new building can't use is never a pass."""
    system = b["sprinkler_system"]
    if system == "NFPA 13":
        return "S", None
    if system == "None":
        return "NS", (f"Table 504.4 note d: the not-sprinklered column of Group {g[0]} is for existing buildings; a new one "
                      "needs a sprinkler system (903.2), a person's check") if g[0] in "HIR" else None
    if system == "NFPA 13R":
        if g[0] != "R":
            return "NS", f"An NFPA 13R system counts only in Group R (903.3.1.2): {g} is held to the not-sprinklered column, a person's check"
        return "S13R", ("An NFPA 13R system counts only where 903.3.1.2 lets it (stories and heights above grade plane, which "
                        "aren't asked here): a person's check")
    if g == "R-3":
        return "S13D", None
    if g == "R-4":
        return "S13D", "An NFPA 13D system counts in Group R-4 Condition 1 only (903.3.1.3): which condition isn't asked here, a person's check"
    return "NS", f"An NFPA 13D system counts only in Groups R-3 and R-4 (903.3.1.3): {g} is held to the not-sprinklered column, a person's check"


def _column(g: str, b: dict, row: dict, area: bool) -> str:
    """The table's column for Group `g` (Tables 504.3, 504.4 and 506.2's keys). One story above grade plane takes S1 only
    when no other story has rooms (`one_level`); a column the row doesn't have is the not-sprinklered one."""
    want = _system(g, b)[0]
    if want == "S" and area:
        want = "S1" if b["stories_above_grade"] <= 1 and b.get("one_level", True) else "SM"
    return want if want in row else "NS"


def _least(values: list):
    return None if any(v is None for v in values) else min(values)


def allowed_area(g: str, b: dict):
    """Table 506.2's cell. A building given as one story above grade plane with rooms on more than one level that may be
    above it takes the smaller of the one-story and the multistory cells: which it is isn't settled (S1 is the smaller for
    Group I-4 in Type IB), and the smaller can't be a false pass."""
    row = _t()["area_506_2"][g]
    column = _column(g, b, row, True)
    if column == "SM" and b["stories_above_grade"] <= 1 and "S1" in row:
        return _least([_cell("area_506_2", g, c, b["construction_type"]) for c in ("S1", "SM")])
    return _cell("area_506_2", g, column, b["construction_type"])


def allowed_area_ns(g: str, b: dict):
    return _cell("area_506_2", g, "NS", b["construction_type"])


def allowed_height(g: str, b: dict):
    return _least([_cell("height_504_3", r, _column(g, b, _t()["height_504_3"][r], False), b["construction_type"]) for r in _height_row(g)])


def allowed_stories(g: str, b: dict):
    return _least([_cell("stories_504_4", r, _column(g, b, _t()["stories_504_4"][r], False), b["construction_type"]) for r in _stories_row(g)])


def reviews(groups, b: dict) -> list[str]:
    """What a person checks for these groups: a sprinkler column the building can't rely on, and a building of four or more
    stories, whose area across all its stories is the rulebook's person's check too (506.2)."""
    out = []
    for g in sorted(groups):
        why = _system(g, b)[1]
        if why and why not in out:
            out.append(why)
    if b["stories_above_grade"] >= 4:
        out.append("Four or more stories above grade plane: the building's area across all its stories is a person's check (506.2)")
    return out


def _sep_row(g: str) -> str:
    if g[0] in "AE":
        return "A, E"
    if g in ("I-1", "I-3", "I-4"):
        return "I-1, I-3, I-4"
    if g[0] == "R":
        return "R"
    if g in ("F-2", "S-2", "U"):
        return "F-2, S-2, U"
    if g in ("B", "F-1", "M", "S-1"):
        return "B, F-1, M, S-1"
    return {"H-3": "H-3, H-4", "H-4": "H-3, H-4"}.get(g, g)


def separation(a: str, b: str, sprinklered: bool):
    """Table 508.4's hours between two groups: 0 for N, None for NP."""
    s = _t()["separation_508_4"]
    order = s["order"]
    i, j = sorted((order.index(_sep_row(a)), order.index(_sep_row(b))))
    cells = s["rows"][order[i]].split()
    pair = cells[2 * (j - i): 2 * (j - i) + 2]
    cell = pair[0 if sprinklered else 1]
    return None if cell == "NP" else 0 if cell == "N" else int(cell)


# ---- what the pane says -----------------------------------------------------------------------------------------------

def num(x) -> str:
    return "unlimited" if x == UL else f"{x:,.0f}"


def dec(x: float, limit: float | None = None) -> str:
    """Two places; more where two would put it on the other side of its limit (0.1004 is "0.1004", never "0.10")."""
    for places in (2, 3, 4, 6):
        s = f"{x:.{places}f}"
        if limit is None or (float(s) <= limit) == (x <= limit):
            return s
    return repr(x)


def hours(h) -> str:
    return "not permitted" if h is None else "no separation" if h == 0 else f"{h}-hour"


def picks(text: str | None) -> dict[str, dict]:
    """`Gordium: Mixed use`: "Level 1: approach=nonseparated, main=A-2, story=1, area=3120; Level 2: ...", by level name. A part
    that doesn't read is left out (so it is asked again)."""
    out = {}
    for part in (text or "").split(";"):
        name, colon, rest = part.partition(":")
        if not colon or not name.strip():
            continue
        got = {}
        for kv in rest.split(","):
            k, eq, v = kv.partition("=")
            k, v = k.strip(), v.strip()
            if k == "approach" and v in APPROACHES or k == "main" and v in tables.groups():
                got[k] = v
            elif k in ("area", "story") and v.isascii() and v.isdecimal() and len(v) <= 9 and (int(v) > 0 or k == "story"):
                got[k] = int(v)
            elif k == "rooms" and v == "none":
                got[k] = v
            elif k == "basement":               # given twice, the last one read; one that doesn't read is no ticks
                got.pop(k, None)
                if ticked := _ticked(v):
                    got[k] = ticked
        out[name.strip()] = got
    return out


KEPT = ("approach", "main", "story", "area", "rooms")     # an outline's walls= kept before 2026-12-21 is let go on the next save


def write_picks(all_: dict[str, dict]) -> str:
    """The mark's text. The 202 tests ticked for a basement are kept only beside story=0: a floor given another number, or
    none, starts again."""
    def kept(v):
        out = []
        for k in KEPT:
            if v.get(k) is not None:
                out.append(f"{k}={v[k]}")
            if k == "story" and v.get("story") == 0 and (ticked := _ticked("+".join(v.get("basement") or []))):
                out.append("basement=" + "+".join(ticked))
        return out
    return "; ".join(f"{n.replace(';', ',').replace(':', ' ')}: " + ", ".join(kept(v)) for n, v in all_.items() if kept(v))


def kept_name(level: str) -> str:
    """A level's name as `Gordium: Mixed use` keeps it."""
    return level.replace(";", ",").replace(":", " ").strip()


# ---- levels with rooms only in another phase ------------------------------------------------------------------------------

NO_ROOMS = "No occupied rooms on this floor in the finished building"


def _named(read: dict) -> set[str]:
    """The levels not ticked that have rooms in the phase read, by name."""
    return {str(e.get("level")) for e in read.get("groups_elsewhere") or []} | {str(n) for n in read.get("unread_levels") or []}


def other_phase_levels(read: dict) -> list[dict] | None:
    """The levels with rooms only in another phase, none in the phase read, so in no step's count: each as `{id, level,
    rooms, answered, says}`. `answered`: the architect said NO_ROOMS (kept in `Gordium: Mixed use` as rooms=none); until
    then a step that speaks for the whole building needs input, and `says` is why. None: an older read, which counts the
    other phases' rooms and not their levels."""
    there = [e for e in read.get("elsewhere") or [] if e.get("rooms")]
    if any(not isinstance(e.get("levels"), list) for e in there):
        return None
    ids = {r.get("level") for r in read["rooms"] if r["state"] != "not_placed"}
    here = {str(l["name"]) for l in read.get("levels") or [] if l["id"] in ids} | _named(read)
    found = defaultdict(list)
    for e in there:
        for l in e["levels"]:
            if l.get("rooms") and str(l.get("level")) not in here:
                found[str(l.get("level"))].append((l["rooms"], e.get("phase") or "another phase"))
    saved = picks((read.get("building") or {}).get("mixed_use"))
    keys = Counter(kept_name(n) for n in {str(l["name"]) for l in read.get("levels") or []} | _named(read) | set(found))
    out = []
    for name, held in found.items():
        n, clash = sum(k for k, _ in held), keys[kept_name(name)] > 1       # an answer two levels share is neither's
        phases = " and ".join(f"{k} in phase {p}" for k, p in held)
        out.append({"id": f"other_phase:{name}", "level": name, "rooms": n,
                    "answered": not clash and saved.get(kept_name(name), {}).get("rooms") == "none",
                    "says": f"Another level's name reads the same as {name} where answers are kept: rename one in Revit" if clash else
                            f"Rooms: {phases}, none in {read.get('phase')}. Add this floor's rooms in phase {read.get('phase')}, or tick the box if it has none"})
    return out


def other_phase_open(read: dict) -> bool:
    """Whether a level with rooms only in another phase still waits for its answer (or an older read can't tell): a step
    that speaks for the whole building isn't done while this is true."""
    levels = other_phase_levels(read)
    return levels is None or any(not p["answered"] for p in levels)


# ---- a basement (202) ---------------------------------------------------------------------------------------------------
# A floor given as 0 is taken out of the stories above grade plane: Table 506.2's one-story column (S1) can then apply, and
# Table 504.4's story limit doesn't count it. So 0 alone is never enough: each test of 202's "story above grade plane" is
# shown beside the question and ticked for that floor first. Until then the floor needs input and counts as a story.

def basement_tests() -> list[dict]:
    return _t()["basement"]["tests"]


def _ticked(text: str | None) -> list[str] | None:
    """"floor+6ft": the tests ticked, in the code's order. Anything that isn't one of them, or one given twice: none."""
    ids = [t["id"] for t in basement_tests()]
    got = [x.strip() for x in (text or "").split("+")]
    return [i for i in ids if i in got] if got and all(x in ids for x in got) and len(set(got)) == len(got) else None


def is_basement(saved: dict) -> bool:
    """Given as 0, and every test of 202 ticked for it."""
    return saved.get("story") == 0 and set(saved.get("basement") or ()) == {t["id"] for t in basement_tests()}


def _basement(saved: dict) -> dict:
    """What the pane shows beside the story's number: the tests in plain words, each with its tick, and the code's words."""
    t = _t()["basement"]
    asked = saved.get("story") == 0
    have = set(saved.get("basement") or ()) if asked else set()
    return {"hint": t["hint"], "asked": asked, "confirmed": is_basement(saved), "ask": t["ask"], "grade_plane": t["grade_plane"],
            "tests": [{"id": x["id"], "text": x["text"], "confirmed": x["id"] in have} for x in t["tests"]],
            "quotes": [{"term": k, "words": v} for k, v in t["quotes"].items()]}



def building(read: dict) -> tuple[dict, list[dict]]:
    """The four facts the tables turn on: Gordium Setup's own marks first, else what was stated here."""
    b = read.get("building") or {}
    setup, mine = b.get("setup") or {}, stated.read(b.get("facts"), "building")
    out, shown, problems = {}, [], []
    for key in BUILDING:
        f = tables.facts()[key]
        given = setup.get(key)
        given = None if given is None or not str(given).strip() else str(given).strip()
        if given is not None and stated.value_of(f, given) is None:      # "nfpa 13r", say: its own answer, by case
            given = next((a for a in f.get("answers") or [] if a.casefold() == given.casefold()), given)
        if key == "construction_type" and given is not None and given.casefold() == "more than one type":
            problems.append("Gordium Setup gives more than one type of construction: each part is its own building (503.1), a person's check")
            given = None
        elif given is not None and stated.value_of(f, given) is None:
            problems.append(f"Gordium Setup's {f['short'].lower()} reads \"{given}\", which isn't an answer here: check it in Gordium Setup")
            given = None
        if given is not None:
            out[key] = stated.value_of(f, given)
            shown.append({"key": key, "label": f["short"], "value": str(out[key]), "setup": SETUP[key]})
            continue
        if mine.get(key) is not None:
            out[key] = mine[key]
        shown.append({**_fact(key, mine.get(key)), "setup": None})
    if problems:
        out["setup_problems"] = problems
    return out, shown


def _fact(key, value):
    f = tables.facts()[key]
    control = "number" if "number" in f else "toggle" if len(f["answers"]) == 2 else "list"
    return {"key": key, "ask": f["ask"], "label": f["short"], "scope": "building", "control": control, "answers": f.get("answers"),
            "value": None if value is None else str(value), "note": None, "section": f["section"]}


LOST = ("not_placed", "not_enclosed")


def _grouped(r) -> bool:
    """A room given an occupancy group: only these count in step 03 (Luke, 2026-12-20). The rest, leftover rooms not
    placed, spaces no room covers, rooms said to be no occupancy, are left out; their floor area is still in the walls'."""
    return bool(r.approved) and r.approved != "none"
WALLS = "inside the exterior walls, to their outside face (202), outlined in orange on the plan"
LOOSE = 1.5                     # a walls area over 1.5 times the story's rooms is asked, not used (the yard or the next block)


def check(read: dict, levels: list[dict], rooms: list) -> dict:
    """Step 03's answer: the building's facts, and one card for each story read with rooms. Whether the building is mixed is
    the building's (508.1): every story's groups count.
    Only rooms the architect has given a group count in the sums (Luke, 2026-12-20); while a placed room has none approved
    ("no group needed" is an approval), or a level's rooms are all in another phase, no story passes."""
    b, shown = building(read)
    saved = picks((read.get("building") or {}).get("mixed_use"))
    floors = {l["id"]: l.get("floor_sf") for l in read.get("levels") or []}
    stories = []
    for lv in levels:
        mine = [r for r in rooms if r.raw.get("level") == lv["id"]]
        on = [r for r in mine if r.raw["state"] == "placed"]
        lost = [r for r in mine if r.raw["state"] in LOST and _grouped(r)]
        if on or lost:
            stories.append((lv, on, lost, _groups(on)))
    def _key(lv):
        return kept_name(lv["name"])
    phased = other_phase_levels(read)
    # every level the read names, ticked or not, with rooms or not: an answer kept under a name two of them share may have
    # been given for the other one (while its plan was the one ticked)
    named = {str(lv["name"]) for lv in levels}
    others_named = (_named(read) | {p["level"] for p in phased or []}) - named
    keys = Counter([_key(lv) for lv in levels] + [_key({"name": n}) for n in others_named])
    def _mine(lv):
        """The level's own answers. Two levels whose names read the same where answers are kept: whose the kept answer is
        isn't known, so it is neither's (no number, no basement) until one is renamed."""
        return {} if keys[_key(lv)] > 1 else saved.get(_key(lv), {})
    def _n(lv):
        return _mine(lv).get("story")
    # a basement isn't a story above grade plane; a floor only given as 0, its tests of 202 not all ticked, still counts
    above = [lv for lv, *_ in stories if not is_basement(_mine(lv))]
    nowhere = 0                                 # a room on no level isn't in the building: it doesn't count
    elsewhere = defaultdict(lambda: defaultdict(float))     # floor by floor: groups given on levels not ticked (508.1)
    unknown = set()
    bare = defaultdict(list)                    # level by level: the rooms with no approved group, whose use could be any
    for lv in levels:
        for r in rooms:
            if r.raw.get("level") == lv["id"] and r.raw["state"] in ("placed", "not_enclosed") and not r.approved:
                bare[lv["name"]].append(r.name)
    for e in read.get("groups_elsewhere") or []:
        g, a = str(e.get("group") or "").strip(), e.get("area_sf")
        if g in tables.all_groups() and g != "none":
            if isinstance(a, (int, float)) and not isinstance(a, bool) and math.isfinite(a) and a > 0:
                elsewhere[str(e.get("level"))][g] += a
            else:                               # a room with a group and no area: its group counts, its area is unknown
                elsewhere[str(e.get("level"))][g] += 0.0
                unknown.add(str(e.get("level")))
        elif g != "none":
            bare[str(e.get("level"))].append(e.get("room") or "Unnamed room")
    if "groups_elsewhere" in read:              # a level not ticked that has rooms and none listed: none has a group
        for n in _named(read) - {str(e.get("level")) for e in read["groups_elsewhere"] or []}:
            bare[n] = bare[n]
    # an add-in that doesn't read them still asks for the other plans
    unread = read.get("unread_levels") if "groups_elsewhere" not in read else []
    everyone = {g for *_, by in stories for g in by} | {g for by in elsewhere.values() for g in by}
    # the groups the architect assigned are the building's: only a grouped room with no area leaves a story unknown
    waiting = [lv["name"] for lv, on, lost, _ in stories if lost or any(_grouped(r) and r.area is None for r in on)] + sorted(unknown)
    # a level not ticked with rooms given a group counts as another story above grade plane, however low it is: whether it
    # is a basement turns on 202's tests, which are ticked on its own card, so its plan is ticked first. (Before 2026-12-21
    # a level below a floor given as story 1 was taken as a basement on that number alone: a walk-out floor often isn't.)
    unticked = sorted(n for n in elsewhere if n not in {lv["name"] for lv, *_ in stories})
    b["one_level"] = len(above) + len(unticked) <= 1
    # Table 504.4 counts stories above grade plane, and the building's count is the architect's own figure: the floors that
    # count as stories are held against it. Floors given one number are one story; a floor with no number, or a 0 without
    # its tests, is one of its own, and so is each level not ticked. More of them than the building is given: no pass.
    counted = len({_n(lv) for lv in above if _n(lv)}) + len([lv for lv in above if not _n(lv)]) + len(unticked)
    top = b.get("stories_above_grade")
    if top and counted > top:
        clash = [lv["name"] for lv in above if keys[_key(lv)] > 1]      # no number can be given these until one is renamed
        b["count_note"] = (f"{counted} floors with rooms count as stories above grade plane and the building is given as {top} (504.4): a person's check. "
                           + (f"{', '.join(clash)} read as one name where answers are kept: rename one in Revit first. " if clash else "")
                           + "Give each floor its story number (the same number for floors of one story; 0, with its tests ticked, for a basement)"
                           + (f"; tick the floor plan of {', '.join(unticked)} to give {'it' if len(unticked) == 1 else 'each'} one" if unticked else "")
                           + "; or correct the building's stories above grade plane")
    def _held(lv):
        """What on the other levels keeps this story from passing: every story's groups decide it (508.1)."""
        if phased is None:
            return "Check again: this read doesn't say which levels the rooms of other phases are on (508.1)"
        if left := {n: names for n, names in bare.items() if n != lv["name"]}:
            tick = [n for n in left if n not in named]
            return ("Rooms with no occupancy group on " + "; ".join(n + (f" ({_some(names)})" if names else "") for n, names in left.items())
                    + ": see step 02" + (f" (tick the floor plan of {', '.join(tick)} to list them)" if tick else "") + EVERY)
        if left := [p["level"] for p in phased if not p["answered"]]:
            return f"{', '.join(left)} {'has' if len(left) == 1 else 'have'} rooms only in another phase: answer for {'it' if len(left) == 1 else 'each'} below" + EVERY
        return None
    shared = defaultdict(list)                  # levels given one story number: one story's area, split
    for lv, *_ in stories:
        if _n(lv):
            shared[_n(lv)].append(lv["name"])
    cards = []
    for lv, on, lost, by in stories:
        others = {**{n: dict(by) for n, by in elsewhere.items()}, **{o["name"]: obi for o, _, _, obi in stories if o["id"] != lv["id"]}}
        cards.append(_story(lv, on, lost, by, b, floors.get(lv["id"]), _mine(lv), everyone, others,
                            [w for w in waiting if w != lv["name"]], (read.get("building") or {}).get("setup") or {},
                            None if unread is None else [str(n) for n in unread], nowhere,
                            [o for o in shared.get(_n(lv), []) if o != lv["name"]], _numbering(_n(lv), b, _mine(lv)),
                            keys[_key(lv)] > 1, sorted(unknown), bare.get(lv["name"], ()), _held(lv)))
    cards = _basements(cards, b, everyone)
    cards += [{"id": p["id"], "name": p["level"], "approaches": [], "groups": [], "main": None, "chosen": None, "rooms": [],
               "other_phase": {"text": NO_ROOMS, "confirmed": p["answered"]}, "filter": PASS if p["answered"] else NEEDS,
               "reason": "Nothing to settle on this floor, by your answer" if p["answered"] else p["says"]} for p in phased or []]
    out = {"building": shown, "levels": cards, "done": bool(stories) and all(c["filter"] == PASS for c in cards)}
    return out


EVERY = "; every story's groups decide whether the building is mixed (508.1)"


def _some(names) -> str:
    return ", ".join(names[:3]) + (f" and {len(names) - 3} more" if len(names) > 3 else "")


def _basements(cards: list[dict], b: dict, everyone: set) -> list[dict]:
    """506.1.3 leaves basements out of the building's area only while their total is within the area a one-story building
    may have. Each basement's own card holds it to this building's area, which settles that for one basement wherever the
    one-story area isn't the smaller. Where it is (Group I-4, Type IB), or there is more than one basement, what an area
    over it means for the building isn't worked out here: a person's check, never a pass."""
    low = [c for c in cards if (c.get("basement") or {}).get("confirmed")]
    if not low or not all(k in b for k in BUILDING) or not everyone:
        return cards
    one = {g: allowed_area(g, {**b, "stories_above_grade": 1, "one_level": True}) for g in sorted(everyone)}
    barred = [g for g in one if one[g] is None]     # not permitted in this construction type: no one-story area to hold to
    least = min([v for v in one.values() if v is not None], default=0)
    areas = [(c.get("area") or {}).get("sf") for c in low]
    total = None if any(a is None for a in areas) else sum(areas)
    smaller = [g for g in one if one[g] is not None and (own := allowed_area(g, b)) is not None and one[g] < own]
    words = quote("506.1.3")
    out = []
    for c in cards:
        note, mine = None, any(c is x for x in low)
        if mine and c["approaches"] and barred:
            note = (f"{', '.join(barred)} in this building is not permitted in this type of construction (Table 506.2), so the area of a one-story "
                    "building that 506.1.3 holds the basements to can't be read: a person's check")
        elif mine and c["approaches"] and len(low) > 1 and (total is None or total > least):
            note = (f"{len(low)} basements" + (f", {num(total)} sf in all, over" if total is not None else ", their area in all not known, against")
                    + f" the {num(least)} sf a one-story building may have (Table 506.2): 506.1.3 doesn't leave them out of the building's area, a person's check")
        elif mine and c["approaches"] and smaller and c["area"]["sf"] > least:
            note = (f"This basement's {num(c['area']['sf'])} sf is over the {num(least)} sf a one-story building may have, which for {', '.join(smaller)} is less than "
                    "this building's own area (Table 506.2): 506.1.3 doesn't leave it out of the building's area, a person's check")
        if note:
            for a in c["approaches"]:
                if a["status"] == "pass":
                    a.update(status="review", passes=False, verdict="Needs review")
                a["notes"].insert(0, f"{note}. 2025 BCNYS §506.1.3 “{words}”")
            c = _verdict(c)
        out.append(c)
    return out


def _numbering(n, b, saved=None) -> str | None:
    """Floor by floor (Luke, 2026-12-20): a building of more than one story asks each floor only for its own story number,
    as its limits turn on it (504.4); one story is story 1. A floor given as 0 is a basement only with 202's tests ticked.
    What's missing, or None."""
    if n == 0 and not is_basement(saved or {}):
        return _t()["basement"]["needs"]
    top = b.get("stories_above_grade")
    if not top:
        return None
    if n is None:
        return None if top <= 1 else "Give this floor its story above grade plane (0 for a basement): its limits turn on it (504.4)"
    if n > top:
        return f"Story {n} is above the building's {top} stories above grade plane: check either"
    return None


def _groups(on: list) -> dict:
    by = defaultdict(float)
    for r in on:
        if r.approved and r.approved != "none":
            by[r.approved] += r.area or 0.0
    return dict(by)


def _story(lv, rooms, lost, by, b, floor_sf, saved, everyone, others, waiting, setup, unread, nowhere=0, shares=(),
           numbering=None, clash=False, unknown_levels=(), bare=(), held=None) -> dict:
    card = {"id": lv["id"], "name": lv["name"], "approaches": [], "groups": [], "main": None, "chosen": saved.get("approach"),
            "rooms": [r.raw["id"] for r in rooms]}
    if clash:
        return {**card, "filter": NEEDS, "reason": f"Another level's name reads the same as {lv['name']} where answers are kept: rename one in Revit"}
    lost = list(lost) + [r for r in rooms if r.area is None and _grouped(r)]
    rooms_sf = sum(r.area or 0.0 for r in rooms)
    grouped = sum(by.values())
    if not (isinstance(floor_sf, (int, float)) and not isinstance(floor_sf, bool) and math.isfinite(floor_sf) and floor_sf > 0):
        floor_sf = None                     # a figure that doesn't read is no area
    area, source, why = None, None, None
    good_walls = bool(floor_sf) and rooms_sf > 0 and rooms_sf <= floor_sf + 0.5 and floor_sf <= LOOSE * rooms_sf
    share_of = None                         # the share (508.2.3) over the smaller of the walls and a stated area: the stricter
    if saved.get("area") and good_walls and floor_sf != saved["area"]:
        share_of = min(float(floor_sf), float(saved["area"]))
    if saved.get("area") and good_walls and floor_sf > saved["area"]:
        area, source = float(floor_sf), WALLS + f"; more than the {num(saved['area'])} sf stated, so the larger is used"
    elif saved.get("area") and rooms_sf > 0 and saved["area"] > LOOSE * max(rooms_sf, floor_sf if good_walls else 0):
        why = (f"The {num(saved['area'])} sf stated is {saved['area'] / max(rooms_sf, floor_sf if good_walls else 0):.1f} times "
               f"{'the walls outlined in orange' if good_walls else 'the rooms'}: check it")
    elif saved.get("area"):
        area, source = float(saved["area"]), "stated"
    elif floor_sf and floor_sf + 0.5 < rooms_sf:
        why = f"The walls outlined in orange on the plan enclose {num(floor_sf)} sf, less than the story's rooms, {num(rooms_sf)} sf: state the story's area"
    elif floor_sf and rooms_sf <= 0:
        why = "The story's rooms have no area: see step 01"
    elif floor_sf and floor_sf > LOOSE * rooms_sf:
        why = (f"The walls outlined in orange on the plan enclose {num(floor_sf)} sf, {floor_sf / rooms_sf:.1f} times the story's rooms, {num(rooms_sf)} sf: "
               "they may take in a yard or another building; state the story's area")
    elif floor_sf:
        area, source = float(floor_sf), WALLS
    else:
        why = "Needs the story's floor area: the walls don't close around all its rooms (outlined in orange on the plan); state it"
    card["area"] = {"sf": area, "source": source, "rooms_sf": rooms_sf, "walls_sf": floor_sf, "stated_sf": saved.get("area"), "share_sf": share_of or area,
                    "ask": not (source or "").startswith(WALLS) or bool(saved.get("area"))}
    story = saved.get("story")
    card["basement"] = _basement(saved)
    card["story"] = {"number": story if story is not None else 1 if b.get("stories_above_grade") == 1 and b.get("one_level") else None,
                     "stated": story is not None, "ask": b.get("stories_above_grade", 0) > 1 or not b.get("one_level", True) or story is not None}
    order = sorted(by, key=lambda g: (-by[g], g))
    card["groups"] = [{"group": g, "label": tables.group_label(g), "colour": tables.groups()[g]["colour"], "sf": by[g]} for g in order]
    main = saved.get("main") if saved.get("main") in by else order[0] if order else None
    card["main"] = main
    if lost:
        return {**card, "filter": NEEDS, "reason": f"{len(lost)} room{'s' if len(lost) > 1 else ''} with a group on this story but no area (not placed or not enclosed): see step 01"}
    if bare:
        return {**card, "filter": NEEDS, "reason": f"{len(bare)} room{'s have' if len(bare) > 1 else ' has'} no occupancy group ({_some(bare)}): see step 02"}
    if nowhere:
        return {**card, "filter": NEEDS, "reason": f"{nowhere} room{'s' if nowhere > 1 else ''} with a group but not placed on any level: see step 01; every group counts (508.1)"}
    if unread is None:
        return {**card, "filter": NEEDS, "reason": "Check again: this read doesn't say whether other levels have rooms (508.1)"}
    if unread:
        return {**card, "filter": NEEDS, "reason": f"Rooms on {', '.join(unread)} aren't checked: tick {'its floor plan' if len(unread) == 1 else 'their floor plans'} (or make one); "
                                                   "every story's groups decide whether the building is mixed (508.1)"}
    if held:
        return {**card, "filter": NEEDS, "reason": held}
    if waiting:
        return {**card, "filter": NEEDS, "reason": f"A room with a group on {', '.join(waiting)} has no area: see step 01{' (tick its floor plan to list it)' if set(waiting) & set(unknown_levels) else ''}; every story's groups decide whether the building is mixed (508.1)"}
    if by and grouped <= 0:
        return {**card, "filter": NEEDS, "reason": "The story's rooms with a group have no area: see step 01"}
    if len(everyone) <= 1:
        if b.get("setup_problems"):
            return {**card, "filter": NEEDS, "reason": b["setup_problems"][0]}
        if "stories_above_grade" not in b:
            return {**card, "filter": NEEDS, "reason": "Needs stories above grade plane: a story with no room read could hold another group (508.1)"}
        if numbering:
            return {**card, "filter": NEEDS, "reason": numbering}
        return {**card, "filter": PASS, "reason": "One group in the building: no mixed use to settle (508.1)" if everyone else "No group in the building"}
    if b.get("setup_problems"):
        return {**card, "filter": NEEDS, "reason": b["setup_problems"][0]}
    if story == 0 and not is_basement(saved):       # asked before anything a person decides: a 0 isn't an answer yet
        return {**card, "filter": NEEDS, "reason": numbering}
    if not by:
        return {**card, "filter": ARCHITECT, "reason": "No group on this story of a mixed building: which occupancy its area counts with (506.2.2) is a person's check"}
    missing = [tables.facts()[k]["short"] for k in BUILDING if k not in b]
    if missing:
        return {**card, "filter": NEEDS, "reason": "Needs " + ", ".join(missing).lower()}
    if numbering:
        return {**card, "filter": NEEDS, "reason": numbering}
    if story and story > b["stories_above_grade"]:
        return {**card, "filter": NEEDS, "reason": f"Story {story} is above the building's {b['stories_above_grade']} stories above grade plane: check either"}
    if area is None:
        return {**card, "filter": NEEDS, "reason": why}
    if area + 0.5 < rooms_sf:
        return {**card, "filter": NEEDS, "reason": f"The story's area, {num(area)} sf, is less than its rooms', {num(rooms_sf)} sf: check the area stated"}
    n = card["story"]["number"]
    card["approaches"] = [_accessory(by, main, area, grouped, b, everyone, others, share_of), _nonseparated(everyone, area, b, by, grouped),
                          _separated(by, area, grouped, n, b, everyone, others)]
    if source == "stated" and not good_walls and len(by) > 1:      # a share over a figure nothing measured confirms
        acc = card["approaches"][0]
        if acc["status"] == "pass":
            acc.update(status="review", passes=False, verdict="Needs review")
        acc["notes"].insert(0, "The 10 percent share (508.2.3) is over the area stated, which the walls don't confirm: a person checks it")
    if shares:                              # one story split over levels: its area, share and sum are of them together
        why = f"Story {story} is shared with {', '.join(shares)}: their areas count together (508.2.3, 508.3.2, 508.4.2), a person's check"
        for a in card["approaches"]:
            if a["status"] == "pass":
                a.update(status="review", passes=False, verdict="Needs review")
            a["notes"].insert(0, why)
    if b.get("count_note"):                 # more floors count as stories than the building is given (504.4)
        for a in card["approaches"]:
            if a["status"] == "pass":
                a.update(status="review", passes=False, verdict="Needs review")
            a["notes"].insert(0, b["count_note"])
    return _verdict(card)


def _verdict(card: dict) -> dict:
    """The card's filter and reason, from its approaches as they stand and the one saved."""
    status = {a["id"]: a["status"] for a in card["approaches"]}
    chosen = card["chosen"]
    if chosen and status[chosen] == "pass":
        return {**card, "filter": PASS, "reason": f"{APPROACHES[chosen][0]}, saved"}
    if chosen and status[chosen] == "review":
        return {**card, "filter": ARCHITECT, "reason": f"{APPROACHES[chosen][0]} was saved: a person checks what its notes say"}
    if chosen:
        return {**card, "filter": FAIL, "reason": f"{APPROACHES[chosen][0]} was saved, and it fails"}
    passing = [APPROACHES[k][0] for k, v in status.items() if v == "pass"]
    if passing:
        return {**card, "filter": ARCHITECT, "reason": "Pick an approach: " + ", ".join(passing) + (" passes" if len(passing) == 1 else " pass")}
    checked = [APPROACHES[k][0] for k, v in status.items() if v == "review"]
    if checked:
        return {**card, "filter": ARCHITECT, "reason": "None passes outright: " + ", ".join(checked) + " a person's check"}
    return {**card, "filter": FAIL, "reason": "None of the three approaches passes"}


def _le(x, limit, unit: str = "") -> str:
    """`x ≤ limit` or `x > limit`, whichever is true, with "not permitted" for a cell that isn't."""
    if limit is None:
        return f"{num(x)}{unit}: not permitted"
    if limit == UL:
        return f"{num(x)}{unit}, no limit"
    shown = num(x) if num(x) != num(limit) or x == limit else f"{x:,.2f}"     # 9,000.40 > 9,000, never "9,000 > 9,000"
    return f"{shown}{unit} {'≤' if x <= limit else '>'} {num(limit)}{unit}"


def _limits(groups, b: dict, story=None) -> tuple[bool, list[str], list[str]]:
    """Height and stories (504.3, 504.4) for the groups given: at the building's stories above grade plane, or, as
    separated, at the story the group is on (508.4.3, 504.2), the top one where that isn't stated. Also what a person
    checks: I-1 within one of its two conditions but not the other."""
    ok, lines, checks = True, [], []
    for g in sorted(groups):
        h, s = allowed_height(g, b), allowed_stories(g, b)
        at = b["stories_above_grade"] if story is None else story
        good_h = h is not None and b["building_height_ft"] <= h
        good_s = s is not None and at <= s
        if g == "I-1" and not (good_h and good_s) and _i1_either(b, at):
            lines.append(f"I-1: height {_le(b['building_height_ft'], h, ' ft')}; {'stories' if story is None else 'story'} {_le(at, s)}, by the stricter condition")
            checks.append("I-1 is within Condition 1 or 2 but not the other (Tables 504.3, 504.4): which isn't asked here, a person's check")
            continue
        ok &= good_h and good_s
        lines.append(f"{g}: height {_le(b['building_height_ft'], h, ' ft')}; " + ("below grade plane" if story == 0 else f"{'stories' if story is None else 'story'} {_le(at, s)}"))
    return ok, lines, checks


def _i1_either(b: dict, at: int) -> bool:
    """Whether I-1 is within its limits under one of its two conditions (the stricter is taken by default)."""
    for hrow, srow in (("I-1 Condition 1, I-3", "I-1 Condition 1"), ("I-1 Condition 2, I-2", "I-1 Condition 2")):
        h = _cell("height_504_3", hrow, _column("I-1", b, _t()["height_504_3"][hrow], False), b["construction_type"])
        s = _cell("stories_504_4", srow, _column("I-1", b, _t()["stories_504_4"][srow], False), b["construction_type"])
        if h is not None and s is not None and b["building_height_ft"] <= h and at <= s:
            return True
    return False


def _h(groups, against, sprinklered: bool) -> tuple[bool, list[str], list[str]]:
    """H-1 apart (415.7), and H-2 to H-5 separated under Table 508.4 all the same (508.2.4, 508.3.3): fails, notes."""
    ok, lines, notes = True, [], []
    if "H-1" in set(groups) | set(against) and len(set(groups) | set(against)) > 1:
        ok = False
        lines.append("H-1: in a detached building not used for other purposes (415.7), fails")
    for g in sorted(groups):
        if g not in H_APART:
            continue
        for o in sorted(set(groups) | set(against)):
            if o == g:
                continue
            h = separation(g, o, sprinklered)
            ok &= h is not None
            notes.append(f"{g} and {o}, separated all the same (508.2.4, 508.3.3): {hours(h)} (Table 508.4)")
    return ok, lines, notes


def _approach(key: str, fails: bool, math_: list[str], notes: list[str], checks: list[str], section: str | None = None) -> dict:
    title, sec = APPROACHES[key]
    sec = section or sec
    status = "fail" if fails else "review" if checks else "pass"
    return {"id": key, "title": title, "status": status, "passes": status == "pass",
            "verdict": {"pass": "Passes", "fail": "Fails", "review": "Needs review"}[status], "math": math_, "notes": checks + notes,
            "section": sec, "quote": quote(sec)}


def _h23(by: dict, area: float, grouped: float, b: dict, everyone: set) -> tuple[bool, list[str]]:
    """506.2.2.1: a building with Group H-2 or H-3 takes its allowable area by 508.4.2, whatever the approach."""
    if not everyone & {"H-2", "H-3"}:
        return True, []
    total, ok = 0.0, True
    caps = {g: allowed_area(g, b) for g in by}
    if any(c is None for c in caps.values()):
        return False, ["H-2 or H-3 in the building: area by 508.4.2 (506.2.2.1); a group isn't permitted, fails"]
    for g, a in by.items():
        total += 0.0 if caps[g] == UL else a / caps[g]
    finite = [c for c in caps.values() if c != UL]
    if area > grouped and finite:
        total += (area - grouped) / min(finite)
    ok = total <= 1 + 1e-9
    return ok, [f"H-2 or H-3 in the building: area by 508.4.2 (506.2.2.1): sum {dec(min(total, 1.0) if ok else total, 1)} {'≤' if ok else '>'} 1.00"]


def _barred(by: dict, others: dict, b: dict, main: str | None = None) -> list[str]:
    """The groups on the building's other levels that this type of construction doesn't permit at all (NP in Table 504.3,
    504.4 or 506.2; as accessory, also 506.2's not-sprinklered area, 508.2.3). A level not ticked has no card of its own
    to fail, and a story can't pass in a building its code doesn't allow: the approach fails, naming the level and group."""
    out = []
    for name, theirs in sorted(others.items()):
        for g in sorted(theirs):
            if g in by:
                continue                    # this story's own line says it
            tables = [t for t, v in (("504.3", allowed_height(g, b)), ("504.4", allowed_stories(g, b)), ("506.2", allowed_area(g, b))) if v is None]
            if main and g != main and not tables and allowed_area_ns(g, b) is None:
                tables = ["506.2, not sprinklered"]
            if tables:
                out.append(f"{name}: {g} is not permitted in this type of construction (Table{'s' if len(tables) > 1 else ''} {', '.join(tables)})")
    return out


def _accessory(by: dict, main: str, area: float, grouped: float, b: dict, everyone: set, others: dict, share_of=None) -> dict:
    """508.2: the other groups on this story at most 10 percent of its floor area (508.2.3), each within its not-sprinklered
    area; every other story the same against this main group; the story within the main group's allowed area."""
    rest = {g: a for g, a in by.items() if g != main}
    share_of = share_of or area
    share = sum(rest.values()) / share_of              # 508.2.3: "10 percent of the floor area of the story"
    lines = [f"Main group: {main}"]
    if rest:
        parts = [num(a) for a in rest.values()]
        if sum(round(a) for a in rest.values()) != round(sum(rest.values())):
            parts = [f"{a:,.1f}" for a in rest.values()]        # addends that add up as shown
        lines += [f"Other groups: {' + '.join(parts)} = {num(sum(rest.values()))} sf",
                  f"{num(sum(rest.values()))} ÷ {num(share_of)} = {dec(share, SHARE)}; {dec(share, SHARE)} {'≤' if share <= SHARE else '>'} 0.10"]
    ok = share <= SHARE
    for g, a in rest.items():
        cap = allowed_area_ns(g, b)
        good = cap is not None and a <= cap
        ok &= good
        lines.append(f"{g}: {_le(a, cap, ' sf')} (Table 506.2, not sprinklered)")
    for name, theirs in others.items():
        if sum(theirs.values()) <= 0:
            continue                        # that story's own card asks for its rooms' area
        off = sum(a for g, a in theirs.items() if g != main) / sum(theirs.values())
        ok &= off <= SHARE
        lines.append(f"{name}: not {main}, {dec(off, SHARE)} of its rooms; {dec(off, SHARE)} {'≤' if off <= SHARE else '>'} 0.10")
    cap = allowed_area(main, b)
    good = cap is not None and area <= cap
    ok &= good
    lines.append(f"Story, as {main}: " + (f"{num(area)} ÷ {num(cap)} = {dec(area / cap, 1)}; {dec(area / cap, 1)} {'≤' if good else '>'} 1.00"
                                          if cap and cap != UL else _le(area, cap, " sf")))
    h_ok, h_lines, h_checks = _limits([main], b)
    hh_ok, hh_lines, notes = _h(list(by), [g for t in others.values() for g in t], b["sprinkler_system"] == "NFPA 13")
    a_ok, a_lines = _h23(by, area, grouped, b, everyone)
    barred = _barred(by, others, b, main)
    ok &= not barred
    lines += barred
    return _approach(ACCESSORY, not (ok and h_ok and hh_ok and a_ok), lines + a_lines + h_lines + hh_lines, notes, reviews(everyone, b) + h_checks)


def _nonseparated(everyone: set, area: float, b: dict, by: dict | None = None, grouped: float = 0.0) -> dict:
    """508.3.2: the most restrictive allowances of every group in the building."""
    caps = {g: allowed_area(g, b) for g in sorted(everyone)}
    least = _least(list(caps.values()))
    strictest = min(caps, key=lambda g: (caps[g] is not None, caps[g] or 0))
    ok = least is not None and area <= least
    lines = [f"Least allowed area of the building's groups: {strictest}, " + (f"{num(caps[strictest])} sf" if caps[strictest] else "not permitted"),
             (f"{num(area)} ÷ {num(least)} = {dec(area / least, 1)}; {dec(area / least, 1)} {'≤' if ok else '>'} 1.00" if least and least != UL
              else f"{num(area)} sf, no limit" if least else "A group isn't permitted in this type of construction")]
    h_ok, h_lines, h_checks = _limits(everyone, b)
    hh_ok, hh_lines, notes = _h(list(everyone), [], b["sprinkler_system"] == "NFPA 13")
    a_ok, a_lines = _h23(by or {}, area, grouped, b, everyone)
    return _approach(NONSEPARATED, not (ok and h_ok and hh_ok and a_ok), lines + a_lines + h_lines + hh_lines, notes, reviews(everyone, b) + h_checks)


def _separated(by: dict, area: float, grouped: float, story, b: dict, everyone: set, others: dict) -> dict:
    """508.4.2: each group's area over its own allowed area, summed, at most 1; the area in no group's rooms (walls, halls,
    rooms with none) counted with the strictest group; each group to its limits at its story; Table 508.4 between them."""
    total, ok, lines, parts = 0.0, True, [], []
    caps = {g: allowed_area(g, b) for g in by}
    for g, a in by.items():
        cap = caps[g]
        if cap is None:
            ok = False
            lines.append(f"{g}: not permitted in this type of construction (Table 506.2)")
            continue
        r = 0.0 if cap == UL else a / cap
        total += r
        lines.append(f"{g}: {num(a)} sf, no limit" if cap == UL else f"{g}: {num(a)} ÷ {num(cap)} = {{r}}")
        if cap != UL:
            parts.append(r)
    rest = max(0.0, area - grouped)
    known = [c for c in caps.values() if c is not None]
    if rest >= 0.5 and known:
        worst = min(known)
        r = 0.0 if worst == UL else rest / worst
        total += r
        g = min((g for g in caps if caps[g] is not None), key=lambda g: caps[g])
        lines.append(f"In no group's rooms (walls, halls): {num(rest)} ÷ {num(worst)}, as {g}, the strictest = "
                     + (f"{num(rest)} sf, no limit" if worst == UL else "{r}"))
        if worst != UL:
            parts.append(r)
    # the addends shown add up to the sum shown, to the fewest places that keep it on the true side of 1.00 (the check is
    # of the exact sum)
    for places in (2, 3, 4, 6):
        if (round(sum(round(x, places) for x in parts), places) <= 1) == (total <= 1 + 1e-9):
            break
    else:
        places = None                       # no rounding keeps the side: the exact figures
    it = iter(parts)
    lines = [l.replace("{r}", f"{next(it):.{places}f}" if places else repr(next(it))) if "{r}" in l else l for l in lines]
    good = total <= 1 + 1e-9
    ok &= good
    shown = (f"{sum(round(x, places) for x in parts):.{places}f}" if places and parts and not math.isnan(total)
             else repr(sum(parts)) + (" (1.00 within rounding)" if good and sum(parts) > 1 else "") if parts else dec(total, 1))
    lines.append(f"Sum: {shown} {'≤' if good else '>'} 1.00")
    if math.isnan(total):
        ok = False
    at = story if story is not None else b["stories_above_grade"]
    if story is None and at > 1:            # one story, one level: it is story 1; more are always numbered (_numbering)
        lines.append(f"This story's number above grade plane isn't stated: taken as the top, story {at}")
    h_ok, h_lines, h_checks = _limits(list(by), b, at)
    ok &= h_ok
    barred = _barred(by, others, b)
    ok &= not barred
    lines += barred
    sprinklered = b["sprinkler_system"] == "NFPA 13"
    notes, seen = [], set()
    pairs = [(x, y, None) for i, x in enumerate(sorted(by)) for y in sorted(by)[i + 1:]]
    pairs += [(x, y, name) for name, theirs in others.items() for x in sorted(by) for y in sorted(theirs) if x != y]
    for x, y, where in pairs:
        if frozenset((x, y)) in seen:
            continue
        seen.add(frozenset((x, y)))
        h = separation(x, y, sprinklered)
        ok &= h is not None
        if h != 0:
            notes.append(f"{x} and {y}" + (f" on {where}" if where else "") + f", where they meet: {hours(h)} (Table 508.4)")
    if "H-1" in everyone:
        ok = False
        lines.append("H-1: in a detached building not used for other purposes (415.7), fails")
    return _approach(SEPARATED, not ok, lines + h_lines, notes, reviews(everyone, b) + h_checks)
