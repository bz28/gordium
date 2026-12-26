"""What the model shows, worked out when Setup opens (GOD-124: "Setup sees what the model shows"): the checker's own
reading of the interior description and the lot facts, with no routes, no rules and no AI, so the Revit Setup form
knows before any check which building checklist lines the model shows (or may show) one of. "None of the others" never
states such a line none; the architect may still answer it by hand (Ben, 2026-12-21).

Before this, Setup learned only `basement_shown`, and only from the last finished check (check.py), so a bulk No could
write "none" over a stair through a floor (GOD-83), a basement level with no rooms (GOD-86) or a lodging use (GOD-85),
and set rules aside as "doesn't apply".

The answer (`shown`) is words for the form, never a verdict:

- `features`: {fact: {"sure", "words"}} each building checklist fact the model, the lot facts or the building block
  show, surely or maybe: the readings the checker sets a stated No aside with (code_scope.features_shown, lot_shows,
  GROUPS_SHOW, the egress balcony increase, an answer that can't be read: code_scope.building_measures), with the
  "Shafts or floor openings" line for each stair through a floor (a maybe: through_floors.stairs_through_floors);
- `basement_shown`: the floor of rooms that may stand below the ground (has_none.below_entrance, as the check sends
  it), else the lowest level with no room below the lowest floor of rooms (through_floors.levels_below_rooms);
- `levels_below_rooms`, `stairs_through_floors`: each, with its words;
- `has_none_not_used`, `none_readings`: as the check sends them (has_none.not_taken; none_readings.readings);
- `levels`: every level, lowest first, with its elevation (feet) and how many rooms stand on it, for the stories
  count's level list (batch task T1, GOD-65);
- `contradiction`: only where stated facts contradict the stated occupancy groups (code_scope.contradiction, GOD-264):
  the Setup form's question card, asked before any check, with what "Check as stated" means and the key its stamp
  carries.
"""

from __future__ import annotations

import math

from model_measurement.interior import has_none, none_readings
from model_measurement.interior.through_floors import _feet, _levels, levels_below_rooms, \
    stairs_through_floors

from model_measurement.interior import may_be_more_stories
from model_measurement.interior.read import Reader
from model_measurement.interior.through_floors import HALF_STORY_FT
from model_measurement.routes import _above_the_ground, _levels_listed
from model_measurement.routes.story_place import ground_of

from . import code_scope, egress

SHAFTS = "shafts_or_floor_openings"
BASEMENTS = "basements"


def _add(out: dict, fact: str, sure: bool, words: str) -> None:
    """A showing kept: a sure one over a maybe, else the first."""
    if fact not in out or (sure and not out[fact]["sure"]):
        out[fact] = {"sure": sure, "words": words}


def _lot_and_building(facts: dict, building, place) -> dict:
    """What the lot facts and the building block show, as the check reads them beside the model (code_scope
    building_measures: lot_shows, GROUPS_SHOW, the egress balcony increase, an answer that can't be read)."""
    out = {}
    for fact, (sure, words) in code_scope.lot_shows(facts, place).items():
        _add(out, fact, sure, words)
    block = {**{k: v for k, v in facts.items() if k in code_scope.FACTS},
             **(building if isinstance(building, dict) else {})}
    groups = block.get("occupancy_groups")
    for group, what in code_scope.GROUPS_SHOW.items():
        if isinstance(groups, list) and group in groups:
            _add(out, "special_rooms_or_uses", True,
                 f"{code_scope.MARK['occupancy_groups']} states Group {group}, {what}")
    if block.get("egress_balcony_increase_taken") is True:
        _add(out, "egress_balconies", True, f"{code_scope.MARK['egress_balcony_increase_taken']} is Yes, and 1017.2.1's "
                                            "travel increase needs an exterior egress balcony")
    for fact in code_scope.WHERE_PROVIDED:
        held = block.get(fact)
        if held is not None and type(held) is not bool:
            _add(out, fact, False, f"{code_scope.MARK[fact]} holds {code_scope.value_words(held)}, {code_scope.ANSWER_UNREAD}")
    return out


def _features(interior: dict, facts: dict, place) -> dict:
    out = _lot_and_building(facts, interior.get("building"), place)
    try:
        model = code_scope.features_shown(interior)
    except Exception:                  # never a crash, never a "none": every feature the model could show may be there
        model = {f: (False, "what the model sends can't be read, so it may show one") for f in code_scope.WHERE_PROVIDED}
    for fact, (sure, words) in model.items():
        _add(out, fact, sure, words)
    return out


def _levels_with_rooms(interior: dict) -> list[dict]:
    ft = _feet(interior)
    if ft is None:
        return []
    try:
        floors = [(r, z) for r, z in has_none.room_floors(interior) if isinstance(r, dict)]
    except (TypeError, AttributeError, ValueError):
        floors = []
    out = []
    for ident, name, z, _ in _levels(interior):
        on = sum(1 for r, rz in floors if (ident is not None and r.get("level") == ident)
                 or (not isinstance(r.get("level"), str) and abs(rz - z) * ft < 0.5))
        out.append({"id": ident, "name": name, "elevation": z * ft, "rooms": on})
    return out


def _safely(read, default, unread: list, what: str):
    try:
        return read()
    except Exception:                  # a description Gordium can't read: never a crash, never a "none" (said)
        unread.append(what)
        return default


def _stories_said(interior: dict, facts: dict) -> str | None:
    """Words for a story count of more than one the check is given (the architect's, the place's or the building
    block's: egress._routes_stories), or one that can't be read; None where none says more than one (a half story
    above the first is a floor a stair runs through: review round 3 of #603's fixes)."""
    block = interior.get("building")
    if block is not None and not isinstance(block, dict):        # it may hold a count (review round 4)
        return "the building block can't be read, so the building may have 2 stories"
    held = block.get("stories_above_grade_plane") if isinstance(block, dict) else None
    if held is not None and not (type(held) is int or type(held) is float and math.isfinite(held)):
        return "the building block's story count can't be read, so the building may have 2 stories"
    stories = egress._routes_stories(interior, facts)
    if not (isinstance(stories, tuple) and stories[0] > 1):
        return None
    n = "more than a million" if stories[0] > 10 ** 6 else \
        f"{stories[0]:g}" if isinstance(stories[0], float) else str(stories[0])
    return stories[1].format(n=n)


MAY_BE_MANY = "The building may have more than one story"
STORY_APART_IN = HALF_STORY_FT * 12      # floors of rooms farther apart than this are two stories (through_floors)
NO_STAIRS_SAID = "the model says there are no stairs, yet "


def _level_names(interior: dict, ids: list) -> list[str]:
    """Each level id's name (`levels`, `all_levels`), else the id."""
    names = {}
    for key in ("levels", "all_levels"):
        got = interior.get(key)
        for lv in got if isinstance(got, list) else []:
            if isinstance(lv, dict) and isinstance(lv.get("name"), str) and lv["name"].strip():
                names.setdefault(str(lv.get("id")), lv["name"])
    return [names.get(i, i) for i in ids]


def _why_many(refused: str) -> str:
    """The egress check's reason for not taking "no stairs" said of the building (the claim's words taken off: the
    model may well show stairs), e.g. "its rooms are on 2 levels (L1 and L2)"; MAY_BE_MANY where its words differ."""
    if not refused.startswith(NO_STAIRS_SAID):
        return MAY_BE_MANY
    why = refused[len(NO_STAIRS_SAID):]
    for end in (": a stair or a ramp", ", so 'no stairs' isn't taken"):
        if end in why:
            return why[:why.index(end)]
    return MAY_BE_MANY


def _many_stories(interior: dict, facts: dict, said: str | None) -> str | None:
    """Why the building has, or may have, more than one story, in words, or None (one story, as far as anything says):
    "{N}-story building" where the architect's or the place's count is more than one; `said` (a count only at most,
    or one that can't be read); two or more levels listed and not marked no story (routes._levels_listed, its fix
    named); else wherever the egress check doesn't take "no stairs" (egress.no_stairs_refused, the description read as
    saying it: every room's, enclosed space's and story outline's level, a level that can't be read, the floors' and
    the ground's heights), in its own words, so Shafts and the egress check share one reading of "may have more than
    one story" (the orchestrator's round 4 on #603)."""
    stated = egress._stated_stories(interior, facts)
    if isinstance(stated, tuple) and 1 < stated[0] <= 10 ** 6 and egress._routes_stories(interior, facts) == stated:
        n = stated[0]
        return f"{n:g}-story building" if isinstance(n, float) else f"{n}-story building"
    if said:
        return said
    listed = _levels_listed(interior)
    if len(listed) > 1:
        names = _level_names(interior, listed)
        shown = " and ".join(names) if len(names) <= 3 else ", ".join(names[:3]) + f" and {len(names) - 3} more"
        return (f"the model lists {len(names)} levels ({shown}), each may be a story (mark a roof or datum level "
                "Gordium: Not a story)")
    # the story part of the egress check's own reading (interior.may_be_more_stories: rooms', enclosed spaces' and
    # story outlines' levels, a level or height that can't be read, floors a story apart), never its landing or step
    # reasons (a step to grade or between rooms is no floor: the orchestrator's round 5 on #603); and the routes'
    # floors a story from the ground stated (routes._above_the_ground)
    reader = Reader(interior.get("units"))
    if refused := may_be_more_stories(interior, reader, None, apart=STORY_APART_IN):
        return _why_many(refused)
    if _above_the_ground(interior, reader, ground_of(facts, None)):
        return "its floors stand a story's height from the ground stated"
    return None


def _contradiction(interior, facts: dict, place) -> dict | None:
    """The stated facts that contradict the stated groups, for the Setup form's question card (code_scope.contradiction:
    the very holds the check's decision gives, its key, and whether a confirmation matches). Never raises: a reading
    that fails asks nothing here, and the check still holds on it (code_scope.decide reads it again)."""
    try:
        building = interior.get("building") if isinstance(interior, dict) else None
        return code_scope.contradiction(facts, building, None, place, interior if isinstance(interior, dict) else None)
    except Exception:
        return None


def shown(interior, facts: dict | None, place=None) -> dict:
    """What the model and the lot facts show (module docstring). `interior`: the interior description
    (gordium.interior/1) or None (then only the lot facts' readings); `place`: the place's folder, whose own names say
    a use. Never raises: a part that can't be read shows its line as may-be, never as none."""
    facts = facts if isinstance(facts, dict) else {}
    out = {"features": _lot_and_building(facts, None, place),
           "levels_below_rooms": [], "stairs_through_floors": [], "levels": []}
    if found := _contradiction(interior, facts, place):
        out["contradiction"] = found
    if not isinstance(interior, dict):
        return out
    unread = []
    if _feet(interior) is None:
        # units that can't be read: no height can be told, so a stair may run through a floor and a level may be a
        # basement wherever the model sends them (never a "none": review round 2)
        unread.append("units")
    # a story count of more than one the check is given, or one that can't be read (words, or None): every reading of
    # the stairs below reads it (review rounds 1-4 of #603's fixes; the orchestrator's round at db2c86c)
    said = _safely(lambda: _stories_said(interior, facts), "a story count the check gives can't be read", unread,
                   "stories")
    below = _safely(lambda: levels_below_rooms(interior), [], unread, "levels")
    out.update({"features": _safely(lambda: _features(interior, facts, place), dict(out["features"]), unread, "features"),
                "levels_below_rooms": below,
                "stairs_through_floors": _safely(lambda: stairs_through_floors(interior, more_floors=bool(said)), [], unread,
                                                         "stairs"),
                "levels": _safely(lambda: _levels_with_rooms(interior), [], unread, "levels")})
    if stairs := out["stairs_through_floors"]:
        more = f" and {len(stairs) - 1} more" if len(stairs) > 1 else ""
        _add(out["features"], SHAFTS, False, f"{stairs[0]['words']}{more}")
    # units that can't be read: the stairs sent, or not sent at all (not read: review of #603, finding 1), may run
    # through a floor; only the architect's "no stairs" (an empty list) shows none
    if "units" in unread and (interior.get("stairs") or interior.get("stairs_found")
                              or not isinstance(interior.get("stairs"), list)):
        _add(out["features"], SHAFTS, False, "the model's units can't be read, so a stair may run through a floor")
    if "stairs" in unread or "features" in unread:
        _add(out["features"], SHAFTS, False, "the model's stairs can't be read, so one may run through a floor")
    if interior.get("stairs") == [] and SHAFTS not in out["features"]:
        # the architect's "no stairs", where the egress check doesn't take it (its own readings' tests,
        # egress.no_stairs_refused), is not stated: a stair may run through a floor (Ben, 2026-12-22, #603)
        if why := _safely(lambda: egress.no_stairs_refused(interior, facts, ground_of(facts, None)),
                          "the model's \"no stairs\" can't be read against its floors", unread, "no stairs"):
            _add(out["features"], SHAFTS, False, f"{why}; a stair may run through a floor")
    if SHAFTS not in out["features"]:
        # the true superset (the orchestrator's review of #603, round 3: simple and safe over clever): a building that
        # has, or may have, more than one story may have a stair, shaft or opening through a floor, enclosed or not;
        # whether each is enclosed is the architect's one click, never Gordium's reading of the stairs
        if many := _safely(lambda: _many_stories(interior, facts, said), MAY_BE_MANY, unread, "stories"):
            _add(out["features"], SHAFTS, False, f"{many}: a stair, shaft or opening may run through a floor; confirm "
                                                 "whether any does")
    basement = _safely(lambda: has_none.below_entrance(interior), None, unread, "levels")
    if basement is None and below:
        lowest = next((b for b in below if isinstance(b.get("elevation"), (int, float))), below[0])
        basement = {"level": lowest["level"], "elevation": lowest["elevation"] if isinstance(lowest.get("elevation"), (int, float))
                    else 0.0, "rooms": 0, "what": lowest["words"]}
    if basement is None and ("levels" in unread or "units" in unread and (interior.get("levels") or interior.get("all_levels"))):
        basement = {"level": None, "elevation": 0.0, "rooms": 0,
                    "what": "the model's levels can't be read, so a basement may stand below its rooms"}
    if basement is not None:
        out["basement_shown"] = basement
    if refused := _safely(lambda: has_none.not_taken(interior), {}, unread, "claims"):
        out["has_none_not_used"] = refused
    if offered := _safely(lambda: none_readings.readings(interior), {}, unread, "readings"):
        out["none_readings"] = offered
    return out
