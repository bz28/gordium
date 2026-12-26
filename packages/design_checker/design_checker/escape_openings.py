"""The Building Code's sleeping rooms, as BCNYS 1031.2 reads them (section group 8a of
docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md): the interior measuring's own sleeping rooms and
marked escape openings (design_checker.egress._escape_openings), each sleeping room then linked to what the
Building Code's own reading of the building already knows of it, with no new geometry:

- `sleeping_room_escape_openings`: how many emergency escape and rescue openings the description marks in it (the
  interior measuring's openings within it); the openings not read, not measured.
- `sleeping_room_fourth_or_higher`: its story's `story_fourth_or_higher_above_grade_plane`, the routes' story part
  of the room's own `level` (1031.2: "sleeping rooms below the fourth story above grade plane").
- `sleeping_room_story_one_exit`: yes where the room's story has one exit (its `story_exit_count` under two:
  1031.2 item 1, Group R-2 "in stories with only one exit or access to only one exit"); a story with two or more
  doesn't show that the room's occupants have access to more than one (each dwelling unit may reach only one, as
  Table 1006.3.4(1) permits: review round 1), so there it is no only where the routes show every way out of the
  room reaches two or more separate and distinct exits that surely lead the story out, through its own space and,
  where the building states no corridor is within a dwelling unit, the corridors only (the routes' space part,
  `exits_reached`: 1006.3, 202 COMMON PATH OF EGRESS TRAVEL, 1016.2.1) and are placed apart as the law's own
  1007.1.1 rule asks (the room's `remoteness_ratio` held to `general.bc_1007_1_1_remoteness`'s check: merge review),
  else not measured. A `confirm` the routes give the room's exit count is said beside it too.
- `sleeping_room_door_to_outside`: whether any door of the room (the routes' door parts whose sides name it) has
  outside on its other side (1031.2 exception 2: an exit door or exit access door that opens directly into a public
  way, yard, court or exterior egress balcony); no, only where every door of the description has both its sides
  read and none of the room's is to outside.

Each one the description or the routes don't give is not measured, with its reason: never a guess, so a rule
reading it needs review. A sleeping room is only a room the description states is one (`sleeping: true`), or an
enclosed space with no room drawn in it (the interior measuring's `maybe`, every row about it a review): never a
room the description says isn't one.

Section group 8d: which openings comply. Each escape-opening rule of the law carries its `limit`, the opening's own
requirement (rule_format/parts.py: the check is exactly "(<limit>) or <set-aside>", so the two can't drift). Each
opening is held to every such limit with the rulebook's own three-valued evaluator (rule_format.formula.evaluate):
it complies only where every limit is known true, it doesn't where any is known false, and otherwise it isn't known.
Then:

- `sleeping_room_compliant_openings`: how many openings in the room are known to comply; not measured where none
  is known to and one isn't known either way (or the openings, or the rules, aren't read).
- `opening_room_other_compliant` on each opening: another opening in its room is known to comply (yes), or every
  other is known not to (no, none other counting no); else not measured.

The limits are the rulebook's (never a size written in this code). Plain code, no AI.
"""

import itertools
import math

from design_checker import code_scope
from rule_format import formula
from rule_format import parts as part_rules
from rule_format.parts import measure_kinds
from rule_format.readings import overruled_ids

KIND = "sleeping_room"
OPENINGS = "emergency_escape_opening"
OUTSIDE = "outside"
LINKED = {"sleeping_room_fourth_or_higher": ("story_fourth_or_higher_above_grade_plane", lambda v: v),
          "sleeping_room_story_one_exit": ("story_exit_count", lambda v: True if v < 2 else None)}
WHY = {
    "no_room": "the sleeping room {name} isn't one room of the description's (no room, or more than one, has its id)",
    "no_level": "the sleeping room {name} doesn't say which level it is on",
    "no_story": "the sleeping room {name}'s level {level} isn't a story the Building Code's routes read",
    "story_not_measured": "the sleeping room {name}'s story: {reason}",
    "openings_not_read": "the description's emergency escape and rescue openings aren't read",
    "doors_not_read": "the description's doors aren't read, so whether the sleeping room {name} has a door to "
                      "outside isn't known",
    "door_sides_not_read": "a door's sides aren't read, so whether the sleeping room {name} has a door to outside "
                           "isn't known",
    "two_exits": "the sleeping room {name}'s story has two or more exits, but whether its occupants have access to "
                 "more than one (not only one, as Table 1006.3.4(1) permits) isn't worked out: {why}",
    "opening_stray": "an emergency escape and rescue opening of the description is within no sleeping room read (none "
                     "named, a room not read, or one that can't be read), so it may be this room's",
    "room_id_shared": "the sleeping room {name}'s id is more than one room's, so which openings and doors are its "
                      "isn't known",
}
NEW_MEASURES = ("sleeping_room_escape_openings", *LINKED, "sleeping_room_door_to_outside")
# section group 8b: each escape opening carries its room's facts that decide whether 1031.2 requires it, so the size
# rules (1031.3, 1031.4) fail only an opening the law asks for (a rule reads only its own part's measures)
FROM_ROOM = {"opening_room_fourth_or_higher": "sleeping_room_fourth_or_higher",
             "opening_room_one_exit": "sleeping_room_story_one_exit",
             "opening_room_door_to_outside": "sleeping_room_door_to_outside"}
COMPLIES = "opening_room_other_compliant"           # section group 8d: on each opening
COUNT = "sleeping_room_compliant_openings"           # section group 8d: on each sleeping room
# GOD-211: the count is of openings that meet the size and sill limits only; where each opens (BCNYS 1031.2: "directly
# into a public way or to a yard or court that opens to a public way, or to an egress balcony that leads to a public
# way") is the flag general.bc_1031_2_openings_to_public_way, a person's check wherever 1031.2 applies.
# Said beside the count's every row (`rests_on`, never holding a pass: rule_format.parts._rests_on), so a row that
# passes on an outside window never reads as saying where the window leads (a balcony not drawn as a Room is outside to
# the model)
COUNT_ONLY = ("this counts the escape openings only; where each one opens is checked on its own row, \"{title}\"")
WHERE_THEY_LEAD_RULE = "general.bc_1031_2_openings_to_public_way"
WHERE_THEY_LEAD_TITLE = "Escape openings open to a public way, yard or court (BCNYS 1031.2)"



def _rests_on(part, story, theirs, mine) -> None:
    """The story figure's reading, said with the room's figure worked from it (a skeptic on #367, and 1028 round 2:
    1031.2 passed on a stair's door out derived from the model, or a stair counted through the level of exit
    discharge, without saying so)."""
    said = _map(story.get("rests_on")).get(theirs)
    if said:
        _own_map(part, "rests_on")[mine] = said

def _stray(parts, openings) -> bool:
    """An opening that may be any room's, as rule_format.parts.rows reads it: one that can't be read (not a mapping,
    no id, an id two parts share), or one within no part of a kind it may sit in (no `within`, a mistyped room, an id
    two parts share); one within a part of another such kind (a basement) is that part's."""
    from rule_format import parts as part_rules
    ids = part_rules._ids(parts)
    kind_of = {p["id"]: k for k, given in parts.items() if isinstance(given, list)
               for p in given if isinstance(p, dict) and isinstance(p.get("id"), str)}
    may = part_rules.registry()[OPENINGS].get("within", [])
    for o in openings:
        if _left_out(o) and ids.get(o["id"]) == 1:
            continue        # the openings the model may leave out (GOD-214): never counted as any room's, never stray
        if not (isinstance(o, dict) and isinstance(o.get("id"), str) and o["id"].strip() and ids.get(o["id"]) == 1
                and isinstance(o.get("measures", {}), dict)):
            return True
        where = o.get("within")
        if not isinstance(where, str) or ids.get(where) != 1 or kind_of.get(where) not in may:
            return True
    return False


def _left_out(o) -> bool:
    """The part standing for the escape openings the model may leave out (rule_format.parts.LEFT_OUT, GOD-214): within
    no room, its own rows say it in its words. It is never one room's opening, so no room's count or other opening's
    compliance reads it (a room's escape openings counted are the ones sent: a pass of 1031.2 stands on one of them
    known to comply, which no opening left out can undo). One within a room (the house's, GOD-217) is no opening of it
    either: never counted, never compliant (round 5 of GOD-217)."""
    return isinstance(o, dict) and bool(part_rules._left_out_words(o)) and isinstance(o.get("id"), str)


def _count(v) -> bool:
    """A whole count of exits, never negative (a hand-built story's null, text, true, NaN, 1.5 or -3 is none)."""
    if isinstance(v, bool) or not isinstance(v, (int, float)):
        return False
    return v >= 0 and (isinstance(v, int) or (v - v == 0 and v.is_integer()))     # a float: finite and whole


def link(parts: dict, description, rules=None, kinds=None, facts=None) -> None:
    """Add the four measures to every sleeping room part in `parts` (the routes' parts and the interior measuring's
    sleeping rooms and openings, together), in place; with the law's `rules`, which openings comply (8d). `kinds`:
    the law's measure kinds (its published certificate's, egress.law["kinds"]), and `facts`: the building facts the
    check states (its values' code_scope.FACTS beside the description's building block), both for 1007.1.1's
    separation of a room's two exits (merge with Chapter 9: its check reads the occupancy group, a text)."""
    rooms = parts.get(KIND)
    if not isinstance(rooms, list):
        return
    given = description.get("rooms") if isinstance(description, dict) else None
    by_id = {}
    for r in given if isinstance(given, list) else []:
        if isinstance(r, dict) and isinstance(r.get("id"), str):
            by_id.setdefault(r["id"], []).append(r)
    stories = {}                                         # one story per id: two sharing one are no one story
    for s in parts.get("story") if isinstance(parts.get("story"), list) else []:
        if isinstance(s, dict) and isinstance(s.get("id"), str):
            stories.setdefault(s["id"], []).append(s)
    spaces = {}                                          # the routes' space parts, by (room id, level)
    for s in _list(parts.get("space")):
        if isinstance(s, dict) and isinstance(s.get("id"), str) and isinstance(s.get("within"), str):
            spaces.setdefault((s["id"], s["within"]), []).append(s)
    openings = parts.get(OPENINGS)
    doors = parts.get("means_of_egress_door")
    stray = isinstance(openings, list) and _stray(parts, openings)
    block = description.get("building") if isinstance(description, dict) else None
    separation = (_separation_check(rules), facts if isinstance(facts, dict) else block,
                  kinds if isinstance(kinds, dict) else {})
    for part in rooms:
        if not isinstance(part, dict) or part.get("maybe"):
            continue                 # an enclosed space that may not be a room at all: every row of it needs review
        if not isinstance(part.get("not_measured", {}), dict):
            part["not_measured"] = {}    # reasons that can't be read: the link's own (its values are popped below)
        if not isinstance(part.setdefault("measures", {}), dict):
            continue                 # a room that can't be read: its rows say so (rule_format.parts)
        part.setdefault("not_measured", {})
        m, why = part["measures"], part["not_measured"]
        for k in NEW_MEASURES:           # the house measuring's "not measured yet" for these, and any value a part
            why.pop(k, None)             # arrives with: this link decides them, never a stale one beside its reason
            m.pop(k, None)
            for key in ("confirm", "rests_on"):            # nor a reading it arrives with for one (merge review;
                if isinstance(part.get(key), dict):        # the line a figure rests on too, never stale)
                    part[key].pop(k, None)
        name = part.get("name") or part.get("id")
        pid = part.get("id")
        more = part.get("more") if isinstance(part.get("more"), dict) else {}
        rid = more.get("described_id", pid)       # the description's id (egress._escape_openings)
        same = by_id.get(rid, []) if isinstance(rid, str) else []
        # the openings marked in it (none counted where the id is more than one room's: review round 1)
        if len(same) > 1:
            why["sleeping_room_escape_openings"] = WHY["room_id_shared"].format(name=name)
        elif stray:
            # the host's words naming the rooms a window may be (GOD-202: its Revit room isn't the one beside it)
            said = [f"{o.get('name') or o.get('id')}: {o['more']['room_unsure']}" for o in openings
                    if isinstance(o, dict) and isinstance(o.get("more"), dict)
                    and isinstance(o["more"].get("room_unsure"), str) and o["more"]["room_unsure"].strip()]
            why["sleeping_room_escape_openings"] = WHY["opening_stray"] + "".join(f" ({s})" for s in said)
        elif isinstance(openings, list):
            m["sleeping_room_escape_openings"] = sum(1 for o in openings if isinstance(o, dict) and o.get("within") == pid
                                                     and not _left_out(o))     # (never the openings left out)
        else:
            why["sleeping_room_escape_openings"] = WHY["openings_not_read"]
        # its story's place and exits
        level = same[0].get("level") if len(same) == 1 else None
        if len(same) != 1:
            reason = WHY["no_room"].format(name=name)
        elif not isinstance(level, str):
            reason = WHY["no_level"].format(name=name)
        elif len(stories.get(level, [])) != 1:
            reason = WHY["no_story"].format(name=name, level=level)
        else:
            reason = None
        for mine, (theirs, worked) in LINKED.items():
            story = stories[level][0] if reason is None else None
            given = story.get("measures") if story is not None else None
            raw = given.get(theirs) if isinstance(given, dict) else None
            known = isinstance(given, dict) and theirs in given
            if known and mine == "sleeping_room_story_one_exit" and not _count(raw):
                # a count that isn't a whole count (null, text, NaN, 1.5, -3): not known, never a crash or two exits
                why[mine] = WHY["story_not_measured"].format(name=name, reason=f"its {theirs} is not a number")
            elif known:
                value = worked(raw)
                if value is None and mine == "sleeping_room_story_one_exit":    # two or more exits: the room's reach
                    value, said = _reach(spaces.get((rid, level)) or [], name, separation)
                    if value is None:
                        why[mine] = WHY["two_exits"].format(name=name, why=said)
                    else:
                        m[mine] = value
                        _rests_on(part, story, theirs, mine)
                        _own_map(part, "more")["exits_reached"] = said
                        confirm = _map(spaces[(rid, level)][0].get("confirm")).get("space_exit_count")
                        if confirm:                      # its routes run through the room it serves: the reading
                            _own_map(part, "confirm")[mine] = confirm
                elif value is None:                      # a story value that settles nothing (null): never a value
                    why[mine] = WHY["story_not_measured"].format(name=name, reason=f"its {theirs} is not given")
                else:
                    m[mine] = value
                    _rests_on(part, story, theirs, mine)
            elif story is not None:
                why[mine] = WHY["story_not_measured"].format(
                    name=name, reason=_map(story.get("not_measured")).get(theirs, "not measured"))
            else:
                why[mine] = reason
        # a door of its own to outside
        if len(same) > 1:
            why["sleeping_room_door_to_outside"] = WHY["room_id_shared"].format(name=name)
            continue
        if not isinstance(doors, list):
            why["sleeping_room_door_to_outside"] = WHY["doors_not_read"].format(name=name)
            continue
        sides = [(d["more"].get("sides") if isinstance(d.get("more"), dict) else None)
                 for d in doors if isinstance(d, dict)]
        if any(not isinstance(s, list) for s in sides) or len(sides) != len(doors):
            if any(isinstance(s, list) and rid in s and OUTSIDE in s for s in sides):
                m["sleeping_room_door_to_outside"] = True
            else:
                why["sleeping_room_door_to_outside"] = WHY["door_sides_not_read"].format(name=name)
            continue
        m["sleeping_room_door_to_outside"] = any(rid in s and OUTSIDE in s for s in sides)
    # which openings comply first, on the openings as given (a `confirm` an opening arrives with that isn't a mapping
    # leaves it not known: 8d review round 2), then the room's facts and readings copied onto them (merge review)
    _compliance(parts, rooms, openings, rules)
    _to_openings(rooms, openings)


def _when(rule) -> str:
    w = rule.get("applies_when")
    return " ".join(w.split()) if isinstance(w, str) else repr(w)


def limits(rules) -> list[str]:
    """Every escape-opening rule's `limit` (section group 8d), in the rulebook's order. None at all (so no opening is
    known to comply) where one such rule has no limit (review round 1 of 8d: never count an opening compliant past a
    rule whose requirement isn't known), or where any such rule's `applies_when` isn't, as parsed, the one of the
    rules that count compliant openings (1031.2's): a limit is held to every opening only because its rule applies
    wherever 1031.2 does (review round 2 of 8d: a narrower rule held where it doesn't apply would be a wrong fail). A
    rule that also asks only some openings, in conditions of the opening's own beside 1031.2's (1031.4, "Where a door
    is provided": applies_when "<1031.2's> and opening_is_door", rule_format.parts.applies_split, GOD-214), is held
    as "not (<those>) or (<limit>)": an opening it doesn't ask complies with it, one it may ask is held to its limit."""
    rules = [r for r in rules or [] if isinstance(r, dict)]
    over = [r for r in rules if r.get("for_each") == OPENINGS]
    counting = [r for r in rules if isinstance(r.get("check"), str) and COUNT in r["check"]]
    if not over or any(not isinstance(r.get("limit"), str) for r in over):
        return []
    if any(r.get("within") != KIND for r in over):       # review round 4: a rule held within another kind (a
        return []                                         # basement's) isn't a sleeping room opening's requirement
    if any(part_rules.rule_problems(r) for r in over + counting):   # review round 3: a rule its own validation
        return []                                                     # refuses (a drifted limit) never counts
    # an answer overrules a reading one of their formulas is written to (its own, or another rule's also_decides): its
    # limit is no longer known (GOD-198 review rounds 1 and 2)
    if {r.get("id") for r in over + counting} & overruled_ids(rules):
        return []
    split = {id(r): part_rules.applies_split(r) for r in over + counting}
    if any(split[id(r)] is None for r in over + counting) or any(split[id(r)][1] for r in counting):
        return []                                         # applies_when not split so, or 1031.2's asks some rooms only
    if len({split[id(r)][0] for r in over + counting}) != 1:
        return []
    # each of the opening's own conditions in its own brackets: its source text has lost them ("(a or b) and c" never
    # read as "a or (b and c)", a limit stricter than the law: review round 3)
    return [f"not ({' and '.join(f'({c})' for c in split[id(r)][1])}) or ({r['limit']})" if split[id(r)][1]
            else r["limit"] for r in over]


def complies(opening: dict, held: list[str]):
    """True where every limit is known true of the opening's own measures, False where any is known false, else None
    (never compliant on an unknown). An opening whose measures aren't a mapping, or that gives a reading to confirm
    (`confirm`) or named readings (`readings`) for a figure a limit reads, isn't known either way: its rows never pass
    on those (review round 2 of 8d)."""
    kinds = measure_kinds(OPENINGS)
    values = opening.get("measures") if isinstance(opening, dict) else None
    if not isinstance(values, dict):
        return None
    read = set().union(*(formula.names(t) for t in held)) if held else set()
    for extra in ("confirm", "readings"):
        given = opening.get(extra)
        if given is not None and (not isinstance(given, dict) or read & set(given)):
            return None
    answers = []
    for text in held:
        try:
            answers.append(bool(formula.evaluate(text, values, kinds)))
        except (formula.MissingMeasure, formula.EvaluationError, formula.FormulaError, ArithmeticError):
            answers.append(None)
    if False in answers:
        return False
    return True if held and all(a is True for a in answers) else None


def _missing(opening, held) -> list[str]:
    """The figures an opening doesn't give that its limits read (for a reason a person can act on)."""
    values = opening.get("measures", {}) if isinstance(opening, dict) else None    # none given: every figure missing
    if not isinstance(values, dict):
        return []
    if any(opening.get(k) is not None and not isinstance(opening.get(k), dict) for k in ("confirm", "readings")):
        return []                                        # its readings can't be read, not a figure missing
    unsure = [t for t in held if complies(opening, [t]) is None]       # only the limits it isn't known on
    return sorted({n for t in unsure for n in formula.names(t)} & set(measure_kinds(OPENINGS)) - set(values))


def _unread(opening) -> str:
    """Why an opening giving every figure isn't known: its readings can't be read (not a mapping), or a reading to
    confirm stands on a figure a limit reads."""
    bad = [k for k in ("confirm", "readings") if opening.get(k) is not None and not isinstance(opening.get(k), dict)]
    return f"its {' and '.join(bad)} can't be read" if bad else "a reading to confirm"


def _unknown_why(answers, held) -> str:
    names = [f"{o.get('name') or o.get('id')} ({', '.join(_missing(o, held)) or _unread(o)})"
             for o, a in answers if a is None and isinstance(o, dict)]
    return ("whether its escape openings comply isn't known: " + "; ".join(names)) if names else \
        "whether its escape openings comply isn't known (one of them can't be read)"


def _compliance(parts, rooms: list, openings, rules) -> None:
    held = limits(rules)
    # the row that checks where the openings lead, as the rulebook titles it (its title moved: still named)
    lead = next((r["title"] for r in rules or [] if isinstance(r, dict) and r.get("id") == WHERE_THEY_LEAD_RULE
                 and isinstance(r.get("title"), str) and r["title"].strip()), WHERE_THEY_LEAD_TITLE)
    by_room, unread = {}, set()
    good, _, doubtful = part_rules._read(parts, OPENINGS, part_rules._ids(parts)) if isinstance(openings, list) \
        else ([], [], set())
    anywhere = any(d is part_rules.ANYWHERE for d in doubtful) or _stray(parts, good or [])
    unread = {d for d in doubtful if isinstance(d, str)}
    for o in good or []:
        if not _left_out(o):                     # the openings left out are no room's (GOD-217: one within a room)
            by_room.setdefault(o.get("within"), []).append(o)
    good_ids = {id(o) for o in good or []}
    for r in rooms:
        if not isinstance(r, dict) or r.get("maybe") or not isinstance(r.get("measures"), dict) \
                or not isinstance(r.get("not_measured"), dict):
            continue                             # a room link left alone (it can't be read): its rows say so
        m, why = r["measures"], r["not_measured"]
        why.pop(COUNT, None)
        m.pop(COUNT, None)
        if isinstance(r.get("rests_on"), dict):
            r["rests_on"].pop(COUNT, None)       # said again below only beside a count made now
        if not isinstance(openings, list):
            why[COUNT] = WHY["openings_not_read"]
            continue
        if not held:
            why[COUNT] = "the law's escape-opening limits aren't read"
            continue
        if "sleeping_room_escape_openings" not in m:            # its openings can't be told apart (a shared id)
            why[COUNT] = why.get("sleeping_room_escape_openings", "its openings aren't known")
            continue
        if not isinstance(r.get("id"), str):
            why[COUNT] = "the sleeping room's id isn't text, so which openings are its isn't known"
            continue
        pairs = [(o, complies(o, held)) for o in by_room.get(r["id"], [])]
        answers = [a for _, a in pairs]
        if anywhere or r.get("id") in unread:     # an opening that may be in it can't be read: never counted as none
            answers.append(None)
        if True in answers or None not in answers:
            m[COUNT] = answers.count(True)
            # said only where a pass can rest on the openings counted (round 1 of GOD-211: a room with none, failing
            # or passing on its story, has no openings to say it of)
            if m[COUNT] >= 1:
                _own_map(r, "rests_on")[COUNT] = COUNT_ONLY.format(title=lead)
        else:
            why[COUNT] = _unknown_why(pairs, held)
    for o in openings if isinstance(openings, list) else []:
        if not isinstance(o, dict) or not isinstance(o.get("measures", {}), dict) \
                or not isinstance(o.get("not_measured", {}), dict) or _left_out(o):
            continue                             # (the openings the model may leave out keep their own words)
        m, why = o.setdefault("measures", {}), o.setdefault("not_measured", {})
        why.pop(COMPLIES, None)
        m.pop(COMPLIES, None)
        if not held:
            why[COMPLIES] = "the law's escape-opening limits aren't read"
            continue
        where = o.get("within") if isinstance(o.get("within"), str) else None
        others = [complies(x, held) for x in by_room.get(where, []) if x is not o]
        if anywhere or where is None or where in unread or id(o) not in good_ids:
            others.append(None)
        if True in others:
            m[COMPLIES] = True
        elif None not in others:
            m[COMPLIES] = False
        else:
            why[COMPLIES] = "whether another escape opening in its room complies isn't known"


def _to_openings(rooms: list, openings) -> None:
    """Copy each sleeping room's four facts onto the escape openings within it (FROM_ROOM): its value, or its reason
    for having none; an opening within no sleeping room read (or a `maybe` one) gets neither, so its rows need review."""
    if not isinstance(openings, list):
        return
    by_id = {}
    for r in rooms:
        if isinstance(r, dict) and isinstance(r.get("id"), str):
            by_id.setdefault(r["id"], []).append(r)
    for o in openings:
        if not isinstance(o, dict) or _left_out(o):        # (the openings the model may leave out: their own words)
            continue
        if isinstance(o.get("measures"), dict):            # the room's facts are only ever the room's: none given
            for mine in FROM_ROOM:                         # by the opening itself stands (review of 4d2cd872)
                o["measures"].pop(mine, None)
        if not isinstance(o.setdefault("measures", {}), dict) or not isinstance(o.setdefault("not_measured", {}), dict):
            continue                              # an unreadable opening: its rows say so (rule_format.parts)
        m, why = o["measures"], o["not_measured"]
        where = o.get("within")
        same = by_id.get(where, []) if isinstance(where, str) else []
        room = same[0] if len(same) == 1 and not same[0].get("maybe") else None
        if room is not None and not (isinstance(room.get("measures"), dict)
                                     and isinstance(room.get("not_measured", {}), dict)):
            room = None                                    # a room that can't be read gives its openings nothing
        for key in ("confirm", "rests_on"):                # a reading of the room's is only ever the room's
            if isinstance(o.get(key), dict):
                for mine in FROM_ROOM:
                    o[key].pop(mine, None)
        for mine, theirs in FROM_ROOM.items():
            why.pop(mine, None)
            given, said = (room["measures"], room.get("not_measured") or {}) if room is not None else ({}, {})
            if room is not None and theirs in given and theirs not in said:     # its own value, no reason beside it
                m[mine] = given[theirs]
                read = _map(room.get("confirm")).get(theirs)
                if read:                                   # the room's value stands on a reading (its routes run
                    if not isinstance(o.get("confirm"), dict):     # through a room it serves): said on the opening
                        o["confirm"] = {}                  # too, so a size rule set aside on it is never a pass
                    o["confirm"][mine] = read
                rests = _map(room.get("rests_on")).get(theirs)   # (#367, 1028 round 3: the story's reading the
                if rests:                                  # room's figure stands on, said on the opening too)
                    if not isinstance(o.get("rests_on"), dict):
                        o["rests_on"] = {}
                    o["rests_on"][mine] = rests
            elif room is not None:
                why[mine] = said.get(theirs, "its room's isn't known")
            else:
                why[mine] = "the room it is in isn't one sleeping room read"


def _map(x) -> dict:
    """A part's field as a mapping, or none where it isn't one (parts built by hand: never a crash)."""
    return x if isinstance(x, dict) else {}


def _own_map(part: dict, key: str) -> dict:
    """The part's own mapping under `key`, made one where it is missing or isn't one (parts built by hand: never a
    crash; merge review of the R-2 reach)."""
    if not isinstance(part.get(key), dict):
        part[key] = {}
    return part[key]


def _list(x) -> list:
    return x if isinstance(x, list) else []


RATIO = "exit_remoteness_ratio"      # the story's 1007.1.1 figure, which the law's rule holds (routes/straight.py)


def _separation_check(rules):
    """The law's 1007.1.1 separation for a story's exits (the check of its one rule over stories reading
    `exit_remoteness_ratio`: general.bc_1007_1_1_remoteness, half the diagonal, or a third with an NFPA 13 system or,
    in Group R, an NFPA 13R one the building may count), or None where
    there isn't exactly one such check (merge review of #240: two exits count only where they are placed apart)."""
    held = [r for r in rules or [] if isinstance(r, dict) and r.get("for_each") == "story"
            and isinstance(r.get("check"), str) and RATIO in _names(r["check"])]
    # an answer overrules a reading its check is written to: two exits are not known apart (GOD-198 rounds 1 and 2)
    if {r.get("id") for r in held} & overruled_ids(rules or []):
        return None
    found = {r["check"] for r in held}
    return next(iter(found)) if len(found) == 1 else None


def _names(text) -> set:
    try:
        return set(formula.names(text))
    except formula.FormulaError:
        return set()


def _apart(check, ratio, building, law_kinds=None):
    """True where the law's separation check holds with the room's own ratio and the building's stated facts under
    every value a fact not stated could take, False where it fails under every one, else None (never two on a guess).
    Each name's kind is the law's own (`law_kinds`: the occupancy group a text of its groups, a sprinkler system a
    yes/no), else the story part's; a name with no kind, or an open one that isn't a yes/no or a few listed values, is
    not this code's guess (None)."""
    facts = code_scope.building_measures(building if isinstance(building, dict) else None)
    names = _names(check)
    story = measure_kinds("story")
    kinds = {RATIO: "number"}
    for n in names - {RATIO}:
        kind = (law_kinds or {}).get(n, story.get(n, "boolean" if n.startswith("sprinklered_") else None))
        if kind is None:
            return None
        kinds[n] = kind
    open_ = sorted(names - {RATIO} - set(facts))
    choices = []
    for n in open_:                                     # every value a fact not stated could take
        if kinds[n] == "boolean":
            choices.append((True, False))
        elif isinstance(kinds[n], (set, frozenset, list, tuple)) and 0 < len(kinds[n]) <= 64:
            choices.append(tuple(sorted(kinds[n], key=str)))
        else:
            return None
    answers = set()
    for combo in itertools.product(*choices):
        values = {**facts, **dict(zip(open_, combo)), RATIO: ratio}
        try:
            answers.add(bool(formula.evaluate(check, values, kinds)))
        except (formula.MissingMeasure, formula.EvaluationError, formula.FormulaError, ArithmeticError):
            return None
    return answers.pop() if len(answers) == 1 else None


def _reach(found: list, name, separation=(None, None, None)):
    """(False, the doors and the exits each reaches) where the routes show every way out of the sleeping room reaches
    two or more separate and distinct exits, placed apart as the law's 1007.1.1 rule asks (`separation`: its check and
    the description's building block); (None, why not) otherwise. `found`: the routes' space parts for the room on its
    level (one expected)."""
    if len(found) != 1:
        return None, f"the routes give {'no' if not found else len(found)} space part(s) for {name}"
    got = _map(found[0].get("more")).get("exits_reached")
    if not isinstance(got, dict):
        return None, str(_map(found[0].get("not_measured")).get("space_exit_count") or "its routes aren't measured")
    whole = (got.get("two") is True and isinstance(got.get("doors"), dict) and bool(got["doors"])
             and all(isinstance(v, list) and all(isinstance(x, str) for x in v) and len(set(v)) >= 2
                     for v in got["doors"].values()))
    if not whole:
        return None, str(got.get("why") or "not every way out of it reaches two exits")
    check, building, law_kinds = separation
    ratio = got.get("remoteness_ratio")
    if check is None:
        return None, "the law's separation of two exits (BCNYS 1007.1.1) isn't read, so they aren't shown apart"
    if isinstance(ratio, bool) or not isinstance(ratio, (int, float)) or not math.isfinite(ratio) or ratio < 0:
        return None, "how far apart the exits it reaches are (BCNYS 1007.1.1) isn't measured"
    ok = _apart(check, float(ratio), building, law_kinds)
    if ok is not True:
        return None, (f"the exits it reaches are {ratio:.3f} of the story's diagonal apart, "
                      + ("under" if ok is False else "not shown to meet")
                      + f" BCNYS 1007.1.1's separation ({check}), so they aren't shown to be two separate and "
                        "distinct exits")
    return False, got["doors"]


__all__ = ["link", "NEW_MEASURES", "complies", "limits"]
