"""Steps 01 and 02 over one read of the model (read_format.md): the pane's whole answer. Nothing is kept between reads:
what the architect confirmed is in the model's marks, so the same model always gives the same answer."""
import re
import math
from collections import Counter, defaultdict
from dataclasses import dataclass, field, replace

from . import connect_rooms, exit_limits, finding, fire_protection, group, mixed_use, occupant_count, room_use, stated, tables
from .finding import ARCHITECT, CONFIRM, DECIDE, FAILS, FIX, MARK, PASSES, REVIEW, ask, item, view

PURPOSE = ("302.1", "Occupancy classification is the formal designation of the primary purpose of the building, structure or "
                    "portion thereof.")
CLARITY = ("107.2.1", "Be of sufficient clarity to indicate the location, nature and extent of the proposed work")
EVERY_ROOM = ("107.2.3", "the construction documents shall designate the number of occupants to be accommodated on every floor, "
                         "and in all rooms and spaces.")
NOTHING = 0.5                  # sq ft: where two walls meet Revit closes a loop of no size and no inside: not a space
HOMES = ("dwelling", "live_work", "lodging")     # the uses 101.2 exception 1 can send to the Residential Code
MANY = 5                       # repeated numbers: more than this are one task
SMALL_SPACE = 10.0             # sq ft: spaces with no room under this (chases, wall cavities) are one task a level


@dataclass
class R:
    """A placed room as the steps read it."""
    raw: dict
    use: tables.Use | None
    proposal: room_use.Proposal
    facts: dict
    decision: group.Decision | None = None
    load: tuple | None = None
    serves: str | None = None
    leans: bool = False            # its group stands on the group the architect says it serves
    unmet: str | None = None       # the group it takes, while no room has it to give: "yet" or "none"
    alone: bool = True             # every room's use is confirmed: what others hold is known
    adds: list = field(default_factory=list)      # a kitchen of no restaurant: those 304.1 adds together, itself too
    values: dict | None = None
    by_fact: dict = field(default_factory=dict)   # a value not known -> the fact asked for it
    notes: dict = field(default_factory=dict)     # said beside a fact of the whole building

    @property
    def id(self):
        return self.raw["id"]

    @property
    def area(self):
        a = self.raw.get("area_sf")
        return a if self.raw["state"] == "placed" and isinstance(a, (int, float)) and not isinstance(a, bool) and math.isfinite(a) and a > 0 else None

    @property
    def name(self):
        name = (self.raw.get("name") or "").strip() or "Unnamed room"
        number = (self.raw.get("number") or "").strip()
        return f"{name} ({number})" if number else name

    @property
    def borrows(self):
        """Its group is another room's: the one it serves, or the dining a kitchen feeds."""
        return self.leans or self.use.table == "kitchen" and self.facts.get("kitchen_serves") == "Yes"

    @property
    def approved(self):
        g = (self.raw.get("group") or "").strip()
        return g if g in tables.all_groups() else None


def check(read: dict) -> dict:
    if read.get("format") != "gordium_docs_read/1":
        raise ValueError("this read of the model isn't one these steps know")
    levels = read.get("levels") or []
    building, notes = _building(read)
    groups = [g.strip() for g in (read.get("building", {}).get("groups") or "").split(",") if g.strip() in tables.groups()]
    placed = [r for r in read["rooms"] if r["state"] != "not_placed"]
    homes = any(room_use.plainly_home(r) for r in placed)
    rooms = []
    for raw in placed:
        use = tables.by_label().get((raw.get("use") or "").strip().casefold())
        rooms.append(R(raw, use, room_use.propose(raw, homes, groups), stated.read(raw.get("facts"), "room")))
    code = None                    # 101.2: these steps are the Building Code's; a building with homes in it says first which it is built to
    def home(r):
        use = r.use or tables.uses().get(r.proposal.use)
        return use.table in HOMES if use else room_use.plainly_home(r.raw)
    if any(home(r) for r in rooms):
        code = building.get("governing_code") or "unknown"
    units = max(building.get("dwelling_units", 0), _in_model(rooms)["dwelling_units"])
    for k, n in _in_model(rooms).items():          # fewer than the model has: no answer
        if building.get(k, n) < n:
            del building[k]
            notes[k] = f"{n} in the model"
    ages = [building.get(k, 0) for k in ("children_older", "children_young")]
    if sum(ages) > building.get("persons_in_care", math.inf):          # more children than persons: no answer
        for k in ("children_older", "children_young"):
            if building.pop(k, None) is not None:
                notes[k] = f"{building['persons_in_care']:,} persons in day care"
    for r in rooms:
        r.facts = {**building, **({"hazard_any": "Yes"} if r.facts.get("hazard") == "Yes" else {}), **r.facts}
        r.notes = notes
    order = {l["id"]: n for n, l in enumerate(levels)}
    rooms.sort(key=lambda r: (order.get(r.raw.get("level"), -1), _natural(r.raw.get("number")), r.name))
    if code in ("unknown", RESIDENTIAL):
        return _not_yet(read, levels, rooms, None if code == "unknown" else code, units)
    first = _step1(read, rooms)
    rooms = [r for r in rooms if r.raw["state"] != "redundant"]
    _decide(rooms)
    second = _step2(read, rooms, building)
    items = first + second
    mixed = mixed_use.check(read, levels, rooms)          # the groups as the architect assigned them
    fire = fire_protection.check(read, levels, rooms, mixed, building)
    occupants = occupant_count.check(read, levels, rooms, mixed)          # step 05: each room's occupant load
    # a step is done only when the steps it stands on are done: step 04 stands on 01, 02 and 03
    below = [n for n, ok in (("01", _step(first)["done"]), ("02", _step(second)["done"]), ("03", mixed["done"])) if not ok]
    fire["alone"] = fire["done"]            # the page's own verdict, before the steps it stands on
    if below:
        fire["done"] = False
        fire["blockers"].append(f"Step {' and '.join(below)} {'is' if len(below) == 1 else 'are'}n't settled yet: this step stands on {'it' if len(below) == 1 else 'them'}")
    # step 05 stands on 01 and 02 (each room's use and group); from 03 it takes only a story's area, and a count on an
    # area the walls don't confirm is a person's check there (occupant_count)
    under = [n for n, ok in (("01", _step(first)["done"]), ("02", _step(second)["done"])) if not ok]
    why = [f"Step {' and '.join(under)} {'is' if len(under) == 1 else 'are'}n't settled yet: this step stands on {'it' if len(under) == 1 else 'them'}"] if under else []
    if mixed_use.other_phase_open(read):    # a floor whose rooms are all in another phase: its people aren't counted until step 03 says it has none
        why.append("Check again: this read doesn't say which levels the rooms of other phases are on, so this step's count can't be taken as the whole building's"
                   if mixed_use.other_phase_levels(read) is None else     # an older add-in's read: step 03 asks about no floor
                   "Step 03 asks about a floor whose rooms are all in another phase: this step's count leaves them out until it is answered")
    occupants["alone"] = occupants["done"]
    if why:
        occupants["done"] = False
        occupants["stands_on"] = ". ".join(why)
    try:
        traced_floors = connect_rooms.floors(read, levels, rooms)
    except Exception:                                  # Step 07 unread never blocks Step 06: the architect's tick stays
        traced_floors = None
    traced = lambda room, level, space, ways, ticked, measured: connect_rooms.tick((traced_floors or {}).get(level), room, space, ways, ticked, measured)
    exits = exit_limits.check(read, levels, rooms, occupants=occupants["rooms"], traced=traced)        # step 06: each room's path to its first choice of two ways, with step 05's people
    # step 06 stands on 05 (each room's people)
    exits["alone"] = exits["done"]
    if not occupants["done"]:
        exits["done"] = False
        exits["stands_on"] = "Step 05 isn't settled yet: this step stands on it"
    connect = connect_rooms.check(read, levels, rooms)    # step 07: its rows are its own (connect.items), not the view's
    return {
        "view": view(items),
        "phase": read.get("phase"),
        "levels": _levels(levels, rooms, read),
        "steps": {"1": _step(first), "2": _step(second), "3": {"done": mixed["done"]}, "4": {"done": fire["done"]},
                  "5": {"done": occupants["done"]}, "6": {"done": exits["done"]},
                  "7": {"done": connect["done"] and _step(first)["done"]}},      # 7 is never done before step 01: a space with no room has doors too
        "mixed": mixed,
        "fire": fire,
        "occupants": occupants,
        "exits": exits,
        "connect": connect,
        "tree": tables.stages(),
        "plan": _plan(rooms),
        "uses": [{"id": u.id, "label": u.label, "list": u.list} for u in tables.uses().values()],
        "groups": [{"value": g, "label": tables.group_label(g), "section": d["section"], "colour": d["colour"]}
                   for g, d in tables.all_groups().items()],
        "code": None,
    }


RESIDENTIAL = "Residential Code"


def _not_yet(read, levels, rooms, code, units) -> dict:
    """Neither step: the code isn't said, or it is the Residential Code, which has no occupancy groups: every room is
    then under it, and none passes or is given anything to keep."""
    note = f"{units} dwelling units: only townhouses, at most 3 stories (§101.2)" if code and units > 2 else None
    return {
        "view": view([]), "phase": read.get("phase"), "levels": _levels(levels, rooms, read), "steps": {"1": {"done": False}, "2": {"done": False}, "3": {"done": False}, "4": {"done": False}, "5": {"done": False}, "6": {"done": False}, "7": {"done": False}},
        "tree": tables.stages(), "plan": [], "uses": [], "groups": [],
        "code": {"fact": _fact("governing_code", code), "says": "No occupancy groups under the Residential Code" if code else None, "note": note,
                 "rooms": [{"id": f"code:{r.id}", "room": r.id, "name": r.name, "level": [r.raw["level"]] if r.raw.get("level") else [], "elements": [r.id],
                            "under": code, "area": sf(r.area)} for r in rooms if r.raw["state"] != "redundant"] if code else []},
    }


def _in_model(rooms: list[R]) -> dict:
    """The least each of the building's counts can be, by its rooms' confirmed uses."""
    n = Counter(r.use.id for r in rooms if r.use)
    return {"guest_rooms": n["guest_room"] + n["lodging_room"], "dwelling_units": n["dwelling_unit"]}


def _natural(text) -> list:
    """Room 2 before room 10."""
    import re
    return [(0, int(p), "") if p.isdigit() else (1, 0, p.lower()) for p in re.findall(r"\d+|\D+", text or "~")]


def _building(read: dict) -> tuple[dict, dict]:
    """The building's facts, and what is said beside one: Gordium's own Project details already give the dwelling units,
    and two figures that differ are no answer."""
    b = read.get("building") or {}
    out, notes = stated.read(b.get("facts"), "building"), {}
    units = b.get("dwelling_units")
    if isinstance(units, int) and units > 0:
        notes["dwelling_units"] = f"{units:,} in Project details"
        if out.setdefault("dwelling_units", units) != units:
            del out["dwelling_units"]
    return out, notes


def _levels(levels, rooms, read) -> list[dict]:
    n = Counter(r.raw.get("level") for r in rooms)
    empty = {a["level"] for a in read.get("empty_areas") or []}
    return [{"id": l["id"], "name": l["name"], "rooms": n[l["id"]]} for l in levels if n[l["id"]] or l["id"] in empty]


def sf(area: float | None) -> str:
    """"1,240 sf"; to a tenth where rounding would hide which side of a limit it is on."""
    if area is None:
        return "Not measured"
    if any((round(area) < n) != (area < n) or (round(area) > n) != (area > n) for n in (750, 1000, 2500)):
        tenth = int(area * 10) / 10 if area < round(area) else -(-area * 10 // 1) / 10
        return f"{tenth:,.1f} sf"
    return f"{max(round(area), 1):,} sf"


# ---- step 01 ---------------------------------------------------------------------------------------------------------

def _no_rooms(read: dict) -> tuple:
    """What an empty list says: rooms placed in another phase are told of, never taken for the proposed building's."""
    here, there = read.get("phase"), [e for e in read.get("elsewhere") or [] if e.get("rooms")]
    if not here or not there:
        return "No rooms", [ask(FIX, "rooms:none", "Place rooms in Revit: Architecture, Room")]
    held = ", ".join(f"{e['rooms']} in {e['phase']}" for e in there)
    return f"No rooms in {here}", [ask(FIX, "rooms:none", f"{held}: place them in a plan of phase {here}")]


def _step1(read: dict, rooms: list[R]) -> list[dict]:
    out = []
    add = lambda *a, **k: out.append(item(a[0], 1, *a[1:], **k))
    if not rooms:
        add("rooms:none", "room_use", *_no_rooms(read)[:1], REVIEW, *EVERY_ROOM, asks=_no_rooms(read)[1])
    for r in rooms:
        lv = [r.raw["level"]] if r.raw.get("level") else []
        if r.raw["state"] != "placed" or r.area is None:
            words = "Two rooms in one space: delete one" if r.raw["state"] == "redundant" else "Close the walls around it"
            add(f"state:{r.id}", "room_placed", r.name, REVIEW, *EVERY_ROOM, level=lv, elements=[r.id],
                asks=[ask(FIX, f"state:{r.id}", words, [r.id])])
        if r.raw["state"] == "redundant":          # one of the two goes: its use and its group are the other's
            continue
        common = {"level": lv, "elements": [r.id], "room": r.id, "values": _values1(r)}
        if r.use:
            add(f"use:{r.id}", "room_use", r.name, PASSES, *PURPOSE, use=r.use.id, use_label=r.use.label, **common)
            continue
        use = r.proposal.use
        why = ask(CONFIRM, f"use:{r.id}", "Confirm its use", [r.id]) if use else ask(MARK, f"use:{r.id}", "Choose its use", [r.id])
        add(f"use:{r.id}", "room_use", r.name, REVIEW, *PURPOSE, use=use, use_label=tables.uses()[use].label if use else None,
            candidates=[u for u in r.proposal.uses if u != room_use.UNKNOWN], asks=[why], **common)
    _numbers(add, rooms)
    _spaces(add, read)
    # what is of the whole project first; then each level: what is wrong in it, its rooms, its spaces with none; then what is in order
    order = {l["id"]: n for n, l in enumerate(read.get("levels") or [])}
    def place(i):
        if i["filter"] == finding.PASS and i["rule"] != "room_use":
            return 2, 0, 0
        if i["rule"] != "room_use" and (len(i["level"]) != 1 or i["id"] == "spaces:bare"):
            return 0, 0, 0                          # of the whole project
        return 1, order.get((i["level"] or [None])[0], -1), {"room_use": 1, "space_has_room": 2}.get(i["rule"], 0)
    return sorted(out, key=place)


def _values1(r: R) -> list[dict]:
    own = (r.raw.get("name") or "").strip()
    return [{"label": "Plan label", "value": own or "None"}, {"label": "Measured area", "value": sf(r.area)}]


def _numbers(add, rooms):
    by = defaultdict(list)
    for r in rooms:
        by["".join((r.raw.get("number") or "").split()).casefold()].append(r)
    twice = [mine for number, mine in by.items() if number and len(mine) > 1]
    if len(twice) > MANY:                          # a schedule numbered level by level is one task, not one a number
        ids = [r.id for mine in twice for r in mine]
        add("numbers:many", "room_number", f"{len(twice)} numbers on more than one room", REVIEW, *CLARITY, elements=ids,
            rooms=[r.name for mine in twice for r in mine], asks=[ask(FIX, "numbers:many", "Give each room its own number", ids)])
    for number, mine in by.items():
        ids, lv = [r.id for r in mine], sorted({r.raw["level"] for r in mine if r.raw.get("level")})
        if not number:
            add("number:", "room_number", f"{len(mine)} room{'s' * (len(mine) > 1)} with no number", REVIEW, *CLARITY, level=lv, elements=ids,
                rooms=[r.name for r in mine], asks=[ask(FIX, "number:", "Give each room a number", ids)])
        elif len(mine) > 1 and len(twice) <= MANY:
            shown = mine[0].raw["number"].strip()
            add(f"number:{number}", "room_number", f"Number {shown} on {len(mine)} rooms", REVIEW, *CLARITY, level=lv, elements=ids,
                rooms=[r.name for r in mine], asks=[ask(FIX, f"number:{number}", "Give each room its own number", ids)])
    if rooms and all(n and len(m) == 1 for n, m in by.items()):
        add("number:all", "room_number", "Room numbers are all different", PASSES, *CLARITY)


def _spaces(add, read):
    spaces = read.get("empty_areas")
    names = {l["id"]: l["name"] for l in read.get("levels") or []}
    if spaces is None:
        add("spaces:unread", "space_has_room", "Spaces with no room not read", REVIEW, *EVERY_ROOM,
            asks=[ask(FIX, "spaces:unread", "Open the model so it can be edited, then check again")])
        return
    left = spaces_left(read)
    has = {r["level"] for r in read["rooms"] if r["state"] != "not_placed"}
    bare = [s for s in left if s["level"] not in has]
    if bare and has:              # a level with no room at all is one question, not one a space
        on = [lv for lv in names if any(s["level"] == lv for s in bare)]
        add("spaces:bare", "space_has_room", f"{len(on)} level{'s' * (len(on) > 1)} with no rooms", REVIEW, *EVERY_ROOM, level=on, spaces=[s["id"] for s in bare],
            rooms=[names[lv] for lv in on], at=[s["at"] for s in bare if s.get("at")][:1], asks=[ask(FIX, "spaces:bare", "Place rooms, or mark as not rooms")])
    by = defaultdict(list)
    for s in left if not has else [s for s in left if s["level"] in has]:
        by[s["level"]].append(s)
    for lv, mine in by.items():                    # one task a level, each space in it shown and ticked on its own
        mine.sort(key=lambda s: -(s.get("area_sf") or 0))
        small = [s for s in mine if (s.get("area_sf") or 0) < SMALL_SPACE]
        parts = [{"label": sf(s.get("area_sf")), "spaces": [s["id"]], "at": [s["at"]] if s.get("at") else []} for s in mine if s not in small]
        if small:
            parts.append({"label": f"{len(small)} under {SMALL_SPACE:g} sf", "spaces": [s["id"] for s in small], "at": [s["at"] for s in small if s.get("at")]})
        one = len(mine) == 1
        add(f"spaces:{lv}", "space_has_room", "Space with no room" if one else f"{len(mine)} spaces with no room", REVIEW, *EVERY_ROOM, level=[lv],
            spaces=[s["id"] for s in mine], at=[p for part in parts for p in part["at"]], parts=[] if one else parts,
            values=[{"label": "Measured area", "value": sf(mine[0].get("area_sf"))}] if one else [],
            asks=[ask(FIX, f"spaces:{lv}", "Place a room, or mark as not a room" if one else "Place rooms, or mark as not rooms")])
    if not left and read["rooms"] and names:
        add("spaces:all", "space_has_room", "Every enclosed space has a room", PASSES, *EVERY_ROOM)


def spaces_left(read: dict) -> list[dict]:
    """The enclosed spaces with no room the architect hasn't said are no rooms. One said so is known again by its level,
    its point (within a foot) and its area (within 5 percent): a space that changed is asked again."""
    names = {l["id"]: l["name"] for l in read.get("levels") or []}
    said = not_rooms(read)
    def known(s):
        if not s.get("at"):
            return False
        x, y = s["at"]
        return any(lv == names.get(s["level"]) and abs(x - a) <= 1 and abs(y - b) <= 1 and abs(area - s["area_sf"]) <= 0.05 * max(area, 1)
                   for lv, a, b, area in said)
    return [s for s in read.get("empty_areas") or [] if (s["area_sf"] >= NOTHING or s.get("at")) and not known(s)]


def not_rooms(read: dict) -> list[tuple]:
    out = []
    for part in ((read.get("building") or {}).get("not_rooms") or "").split(";"):
        lv, at, rest = part.rpartition("@")
        try:
            x, y, area = (float(v) for v in rest.split(","))
        except ValueError:
            continue
        if at and math.isfinite(x + y + area):
            out.append((lv.strip(), x, y, area))
    return out


# ---- step 02 ---------------------------------------------------------------------------------------------------------

def _decide(rooms: list[R]):
    """Every confirmed room's group. Rooms that stand on their own first, then kitchens by the dining they serve, then
    the rooms that take the group they serve."""
    known = [r for r in rooms if r.use]
    everyone = len(known) == len(rooms)
    for r in known:
        r.load = group.occupant_load(r.use, r.area, r.facts)
    kitchens = [r for r in known if r.use.table == "kitchen"]
    apart = [r for r in kitchens if r.facts.get("kitchen_serves") != "Yes"]       # 304.1: those of no restaurant
    kitchen_low = sum(r.area or 0 for r in apart if r.facts.get("kitchen_serves") == "No")
    kitchen_high = sum(r.area for r in apart) if everyone and all(r.area for r in apart) else None
    for r in apart:
        r.adds = apart
    school = any(r.use.table in ("classroom", "religious_education", "day_care") for r in known) or not everyone

    care, waits = _care(known, everyone)

    def settle(r: R, serves, dining=None):
        r.serves = r.facts.get("serves") or serves
        serves_e = r.serves == "E" if r.serves else None if school else False
        area = None if r.area is None else (r.area, r.area)
        values = {"area_sf": area, "load": r.load, "kitchen_area": (kitchen_low, kitchen_high), "serves_e": serves_e, **care}
        facts = dict(r.facts)
        if r.load and r.load[0] >= 50:                                     # its tenant space holds at least the room's own
            values["tenant_load"] = (r.load[0], None)
        elif r.load is None:                  # not believed while its own isn't known: what its own waits on is asked instead
            if facts.pop("tenant_load", None) is not None:
                values["tenant_load"] = None
        elif facts.get("tenant_load", 0) < (r.load[1] or r.load[0]):      # less than its own: no answer
            facts.pop("tenant_load", None)
        by_fact = {"serves_e": "serves", **waits}
        if r.area is not None or r.use.load == "seats":
            if r.load is None:
                by_fact["load"] = {"seats": "seats", "pool": "water_sf"}.get(r.use.load, "stated_load")
            elif r.load[0] != r.load[1]:
                by_fact["load"] = "spectators" if r.use.table == "sport" and "spectators" not in r.facts \
                    else "water_sf" if r.use.load == "pool" and "water_sf" not in r.facts else "stated_load"
        if "tenant_load" in values and values["tenant_load"] is None and "load" in by_fact:      # with no area, the walls
            by_fact["tenant_load"] = by_fact["load"]
        r.values, r.alone, r.by_fact = values, everyone, by_fact
        r.decision = group.decide(r.use, group.Known(facts, values, r.serves, dining, by_fact))
        said = r.facts.get("serves")
        r.leans = bool(said and r.decision.outcome and r.decision.outcome != group.decide(
            r.use, group.Known({k: v for k, v in facts.items() if k != "serves"}, {**values, "serves_e": None if school else False}, None, dining, by_fact)).outcome)

    for r in known:
        settle(r, None)
    dining = _one({g for r in known if r.use.table == "dining" for g in _groups(r)}) if everyone else None
    for r in kitchens:
        settle(r, None, dining)
    main = _main(rooms)
    for r in known:
        if r.decision.outcome is None or not r.use.main or r.facts.get("accessory") == "Yes":
            settle(r, main, dining)
    # a room that takes the group it serves gives it to no other, and never to itself
    own = [_groups(r) for r in known if r.use.main and r.facts.get("accessory") != "Yes" and not r.borrows]
    have, open_ = {g for gs in own for g in gs}, not everyone or (None,) in own
    for r in known:
        if r.leans and r.facts["serves"] not in have:
            r.unmet = "yet" if open_ else "none"
    # 303.3: a kitchen has the group of the dining it serves, so there must be some, its own group standing
    tables_ = [r for r in known if r.use.table == "dining"]
    fed = {g for r in tables_ if not r.unmet for g in _groups(r)}
    for r in kitchens:
        if r.facts.get("kitchen_serves") != "Yes" or (o := r.decision.outcome) is None or o.section != "303.3":
            continue
        r.unmet = None if o.groups[0] in fed else "yet" if not everyone or None in fed else "none"
        if o.groups != ("A-2",) and (own_ := next((d.decision.outcome for d in tables_ if _groups(d) == o.groups), None)):
            r.decision.outcome = replace(o, section=own_.section, quote=own_.quote)


BOTH, OLDER, YOUNG = "Both ages of children", "Children over 2½", "Children 2½ or younger"


def _care(known: list[R], everyone: bool) -> tuple[dict, dict]:
    """The day care as a whole, for each of its rooms: its children by age (305.2 and 308.5.1 count children of one age, not
    everyone in care), and whether every room with the younger has its exit door. And the facts that would tell them."""
    rooms = [r for r in known if r.use.table == "day_care" and r.facts.get("care_place") != "A place of worship, during services"]
    if not rooms:
        return {"older_in_care": None, "young_in_care": None, "care_exits": None}, {}
    facts, ages = rooms[0].facts, {r.facts.get("care_age") for r in rooms}
    n, told = facts.get("persons_in_care"), everyone and None not in ages

    def count(key, age):
        if (said := facts.get(key)) is not None:
            return said, said
        if n is None:
            return None
        if told and ages == {age}:
            return n, n
        return (0, 0) if told and not ages & {age, BOTH} else (0, n)
    doors = [r.facts.get("care_exit") for r in rooms if r.facts.get("care_age") in (YOUNG, BOTH)]
    exits = False if "No" in doors else True if told and None not in doors else None
    return ({"older_in_care": count("children_older", OLDER), "young_in_care": count("children_young", YOUNG), "care_exits": exits},
            {"older_in_care": "children_older", "young_in_care": "children_young"} if told else {})


def _one(groups: set):
    return next(iter(groups)) if len(groups) == 1 and None not in groups else None


def _groups(r: R) -> tuple:
    """The room's group as it stands: the one the code gives, or the one approved of several it allows; (None,) unknown."""
    o = r.decision.outcome if r.decision else None
    if o is None:
        return (None,)
    if len(o.groups) == 1 and o.settled:
        return o.groups
    return (r.approved,) if r.approved in o.groups else (None,)


def _main(rooms: list[R]) -> str | None:
    """The one group every room that stands on its own has, or None while any isn't known or there are two or more. A room
    that takes a group must find it on another: what only such rooms say is no group of the building's."""
    got, stands = set(), set()
    for r in rooms:
        if r.use is None:
            return None
        if r.use.main is False or r.facts.get("accessory") == "Yes":
            continue
        got.update(_groups(r))
        if not r.borrows:
            stands.update(_groups(r))
    one = _one(got - {"U"})
    return one if one in stands else None                       # a private garage or a shed serves the building too: never what it is


def _step2(read: dict, rooms: list[R], building: dict) -> list[dict]:
    out = []
    if not rooms:
        name, asks = _no_rooms(read)
        return [item("group:none", 2, "302.1", name, REVIEW, *PURPOSE, asks=asks)]
    for r in rooms:
        common = {"level": [r.raw["level"]] if r.raw.get("level") else [], "elements": [r.id], "room": r.id,
                  "approved": r.approved, "schedule_says": (r.raw.get("occupancy") or "").strip() or None}
        if r.use is None:
            out.append(item(f"group:{r.id}", 2, "302.1", r.name, REVIEW, *PURPOSE, **common, unconfirmed=True, values=_values1(r)[1:],
                            asks=[ask(MARK, f"use:{r.id}", "Confirm its use" if r.proposal.use else "Choose its use", [r.id], goto=1)]))
            continue
        out.append(_room2(r, common))
    return out


def _marked(r: R) -> str | None:
    """The group the architect has already written on the room: its Occupancy, or after its name ("Deliveries (U)")."""
    said = [(r.raw.get("occupancy") or "").strip().upper(), *re.findall(r"\(([A-Z](?:-\d)?)\)\s*$", (r.raw.get("name") or "").upper())]
    return next((g for g in said if g in tables.groups()), None)


def _room2(r: R, common: dict) -> dict:
    d, o = r.decision, r.decision.outcome
    common.update(use=r.use.id, use_label=r.use.label, values=_values2(r), facts=_room_facts(r))
    if o is None:
        facts = tables.facts()
        walls = [k for k in ("area_sf", "load", "tenant_load") if k in d.missing]
        if d.ask:
            key = d.ask[0]
            f = facts[key]
            a = ask(MARK, f"fact:{key}" if f["scope"] == "building" else f"fact:{key}:{r.id}", f["ask"], [r.id], field=key)
            section, quote = _cite(r, [key], f["section"])
        elif walls:
            a = ask(FIX, f"state:{r.id}", "Close the walls around it", [r.id])
            section, quote = _cite(r, walls)
        elif r.alone and d.missing[0] == "kitchen_area":
            a = _kitchens(r)
            section, quote = _cite(r, ["kitchen_area"])
        elif r.alone and d.missing[0] in ("older_in_care", "young_in_care", "care_exits"):
            a = ask(MARK, "care:all", "Answer for the other day care rooms", [r.id])
            section, quote = _cite(r, d.missing[:1])
        else:
            a = ask(MARK, "uses:all", "Confirm every room's use", [r.id], goto=1)
            section, quote = _cite(r, d.missing[:1])
        return item(f"group:{r.id}", 2, section, r.name, REVIEW, section, quote, asks=[a], suggested=[], **common)
    common["suggested"] = list(o.groups)
    here = (f"group:{r.id}", 2, o.section, r.name)
    feeds = r.use.table == "kitchen" and r.facts.get("kitchen_serves") == "Yes"
    said = o.groups[0] if feeds else r.facts.get("serves")
    if r.unmet and (r.approved in (None, said) or said not in o.groups and r.approved in o.groups):      # never passed on a group no room here has
        if r.unmet == "none" and feeds:
            return item(*here, REVIEW, o.section, o.quote, asks=[ask(MARK, f"no_dining:{r.id}", f"No {said} dining room here", [r.id], field="kitchen_serves")], **{**common, "suggested": []})
        if r.unmet == "yet":                       # not a suggestion until that group is somewhere
            common["suggested"] = []
        a = ask(MARK, f"none_yet:{said}", f"No room is {said} yet", [r.id]) if r.unmet == "yet" else ask(DECIDE, f"group:{r.id}", f"No room here is {said}", [r.id])
        return item(*here, REVIEW, o.section, o.quote, asks=[a], **common)
    if not o.settled:
        why = "Approved" if r.approved else None
        return item(*here, REVIEW, o.section, o.quote, reason=why, asks=[ask(DECIDE, f"group:{r.id}", "The code leaves this to you", [r.id])], **common)
    if r.approved is None and (marked := _marked(r)) and marked not in o.groups:
        return item(*here, REVIEW, o.section, o.quote, **common,
                    asks=[ask(DECIDE, f"group:{r.id}", f"Marked {marked}; §{o.section} gives {' or '.join(o.groups).replace('none', 'no group')}", [r.id])])
    if r.approved is None:
        words = f"Approve {o.groups[0]}" if len(o.groups) == 1 and o.groups[0] in tables.groups() else f"Approve {tables.group_label(o.groups[0]).lower()}" if len(o.groups) == 1 else "Choose " + " or ".join(tables.group_label(g).split(" ")[0] if g in tables.groups() else tables.group_label(g) for g in o.groups)
        return item(*here, REVIEW, o.section, o.quote, asks=[ask(CONFIRM if len(o.groups) == 1 else DECIDE, f"group:{r.id}", words, [r.id])], **common)
    if r.approved in o.groups:
        return item(*here, PASSES, o.section, o.quote, **common)
    gives = " or ".join(o.groups)
    return item(*here, FAILS, o.section, o.quote, reason=f"Approved {r.approved}; §{o.section} gives {gives}", **common)


def _kitchens(r: R) -> dict:
    """What 304.1's total waits on, every use confirmed: whether a kitchen is a restaurant's, then a kitchen's area."""
    unsure = [k for k in r.adds if k.facts.get("kitchen_serves") != "No"]
    if unsure:
        k, words = unsure[0], tables.facts()["kitchen_serves"]["ask"]
        if k is not r:                             # asked under this kitchen, of another: name it
            words = words.replace(" it ", f" {k.name} ", 1)
        return ask(MARK, f"fact:kitchen_serves:{k.id}", words, [k.id], field="kitchen_serves")
    bare = [k for k in r.adds if k.area is None]
    return ask(FIX, f"state:{bare[0].id}" if len(bare) == 1 else "kitchens:area", "Close the walls around " + ", ".join(k.name for k in bare),
               [k.id for k in bare])


def _cite(r: R, keys: list, section: str | None = None) -> tuple:
    """The code an ask stands on, a section with its own quote: the row that waits on what is asked; else this use's
    first row still open, of the fact's own section if one is."""
    for key in keys:
        if got := _row_of(r.use, key, r):
            return got
    open_ = [row for row in tables.rows(r.use) if not _ruled_out(row, r)] or list(tables.rows(r.use))
    row = next((row for row in open_ if row["section"] == section), open_[0])
    return row["section"], row["quote"]


def _ruled_out(row: dict, r: R) -> bool:
    known = group.Known(r.facts, r.values or {}, r.serves)
    return any(group._holds(k, want, known) is False for k, want in (row.get("when") or {}).items())


def _row_of(use: tables.Use, key: str, r: R):
    """The code a question comes from: the first row that turns on it, or on a value it is asked for, and may still hold."""
    alias = {"serves": None, "seats": "load", "water_sf": "load", "stated_load": "load", "children_older": "older_in_care", "children_young": "young_in_care"}
    keys = {alias.get(key, key)} | {v for v, f in r.by_fact.items() if f == key}
    for row in tables.rows(use):
        if _ruled_out(row, r):
            continue
        if keys & set(row.get("when") or {}) or (None in keys and {"served", "dining"} & set(row.get("groups") or [row.get("group")])):
            return row["section"], row["quote"]
    return None


def _values2(r: R) -> list[dict]:
    out = [{"label": "Use", "value": r.use.label}, {"label": "Measured area", "value": sf(r.area)}]
    turns_on = {k for row in tables.rows(r.use) for k in row.get("when") or {}}
    if "load" in turns_on:
        out.append({"label": "Occupant load", "value": _load_words(r), "how": _load_how(r), "section": _load_section(r)})
    if "kitchen_area" in turns_on and r.facts.get("kitchen_serves") == "No":
        low, high = r.values["kitchen_area"]
        out.append({"label": "Commercial kitchens together", "value": sf(low) + ("" if low == high else " or more"), "section": "304.1"})
    return out


def _load_words(r: R) -> str:
    if r.load is None:
        return "Not known"
    low, high = r.load
    return f"{low:,}" if low == high else f"{low:,} or more" if high is None else f"{low:,} to {high:,}"


def _load_section(r: R) -> str:
    return {"seats": "1004.6", "pool": "1004.3"}.get(r.use.load, "1004.5")


def _load_how(r: R) -> str | None:
    f = tables.load_factors().get(r.use.load)
    if f and f["factor"] and r.area:
        return f"{sf(r.area)} ÷ {f['factor']} {f['area']}"
    return None


def _room_facts(r: R) -> list[dict]:
    """The facts this room's group turns on: those answered, in the order asked, then the one to answer now."""
    turns_on = []
    for row in tables.rows(r.use):
        for k in row.get("when") or {}:
            k = {"older_in_care": "children_older", "young_in_care": "children_young"}.get(k, k)
            if k in tables.facts() and k not in turns_on:
                turns_on.append(k)
        if "served" in (row.get("groups") or [row.get("group")]) and "serves" not in turns_on:
            turns_on.append("serves")
    for k in ("seats", "water_sf", "stated_load"):
        if k in r.facts and (r.use.load in ("seats", "pool", "bowling_center") or r.use.table == "sport") and "load" in {k for row in tables.rows(r.use) for k in row.get("when") or {}}:
            turns_on.insert(0, k)
    if r.use.table in HOMES and r.facts.get("governing_code"):          # which code it is built to is changed in any home
        turns_on.insert(0, "governing_code")
    now = r.decision.ask[:1]
    out = [_fact(k, r.facts.get(k), r.notes.get(k)) for k in turns_on if r.facts.get(k) is not None and k not in now]
    if "serves" in turns_on and r.facts.get("serves") is None and r.serves and "serves" not in now and r.decision.outcome:
        out.append(_fact("serves", r.serves, "The building's one main group"))
    return out + [_fact(k, None, r.notes.get(k)) for k in now]


def _fact(key: str, value, note=None) -> dict:
    f = tables.facts()[key]
    control = "number" if "number" in f else "groups" if f.get("groups") else "toggle" if len(f["answers"]) == 2 else "list"
    return {"key": key, "ask": f["ask"], "label": f["short"], "scope": f["scope"], "control": control, "answers": f.get("answers"),
            "value": None if value is None else str(value), "note": note, "section": f["section"]}


# ---- the pane --------------------------------------------------------------------------------------------------------

def _step(items: list[dict]) -> dict:
    return {"done": bool(items) and all(i["filter"] == finding.PASS for i in items)}


def _plan(rooms: list[R]) -> list[dict]:
    """Each room's shade: its approved group, or the one suggested (a preview). Two allowed, or none yet: no shade."""
    out = []
    for r in rooms:
        o = r.decision.outcome if r.decision else None
        g = r.approved or (o.groups[0] if o and len(o.groups) == 1 and o.settled else None)
        if g and r.use:
            out.append({"room": r.id, "level": r.raw.get("level"), "group": g, "colour": tables.all_groups()[g]["colour"],
                        "approved": r.approved is not None, "area_sf": r.area})
    return out
