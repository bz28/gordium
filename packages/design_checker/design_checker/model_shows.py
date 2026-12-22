"""What the model shows, worked out when Setup opens (GOD-124: "Setup sees what the model shows"): the checker's own
reading of the interior description and the lot facts, with no routes, no rules and no AI, so the Revit Setup form
knows before any check which building checklist lines the model shows (or may show) one of. "None of the others" never
states such a line none; the architect may still answer it by hand (Ben, 2026-12-21).

Before this, Setup learned only `basement_shown`, and only from the last finished check (check.py), so a bulk No could
write "none" over a stair through a floor (GOD-83), a basement level with no rooms (GOD-86) or a lodging use (GOD-85),
and set rules aside as "doesn't apply".

The answer (`shown`) is words for the form, never a verdict:

- `features`: {fact: {"sure", "words"}} each building checklist fact the model or the lot facts show, surely or maybe
  (code_scope.features_shown and lot_shows, the very readings the checker sets a stated No aside with), with the
  "Shafts or floor openings" line for each stair through a floor (a maybe: through_floors.stairs_through_floors);
- `basement_shown`: the floor of rooms that may stand below the ground (has_none.below_entrance, as the check sends
  it), else the lowest level with no room below the lowest floor of rooms (through_floors.levels_below_rooms);
- `levels_below_rooms`, `stairs_through_floors`: each, with its words;
- `has_none_not_used`, `none_readings`: as the check sends them (has_none.not_taken; none_readings.readings);
- `levels`: every level, lowest first, with its elevation (feet) and how many rooms stand on it, for the stories
  count's level list (batch task T1, GOD-65).
"""

from __future__ import annotations

from model_measurement.interior import has_none, none_readings
from model_measurement.interior.through_floors import _feet, _levels, levels_below_rooms, stairs_through_floors

from . import code_scope

SHAFTS = "shafts_or_floor_openings"
BASEMENTS = "basements"


def _features(interior: dict, facts: dict, place) -> dict:
    shown = {**code_scope.lot_shows(facts, place)}
    for fact, (sure, words) in code_scope.features_shown(interior).items():
        if fact not in shown or (sure and not shown[fact][0]):
            shown[fact] = (sure, words)
    out = {fact: {"sure": sure, "words": words} for fact, (sure, words) in shown.items()}
    stairs = stairs_through_floors(interior)
    if stairs and SHAFTS not in out:
        more = f" and {len(stairs) - 1} more" if len(stairs) > 1 else ""
        out[SHAFTS] = {"sure": False, "words": f"{stairs[0]['words']}{more}"}
    return out


def _levels_with_rooms(interior: dict) -> list[dict]:
    ft = _feet(interior)
    if ft is None:
        return []
    floors = has_none.room_floors(interior)
    out = []
    for ident, name, z in _levels(interior):
        on = sum(1 for r, rz in floors if r.get("level") == ident or (r.get("level") is None and abs(rz - z) * ft < 0.5))
        out.append({"id": ident, "name": name, "elevation": z * ft, "rooms": on})
    return out


def shown(interior, facts: dict | None, place=None) -> dict:
    """What the model and the lot facts show (module docstring). `interior`: the interior description
    (gordium.interior/1) or None (then only the lot facts' readings); `place`: the place's folder, whose own names say
    a use."""
    facts = facts if isinstance(facts, dict) else {}
    out = {"features": {fact: {"sure": sure, "words": words}
                        for fact, (sure, words) in code_scope.lot_shows(facts, place).items()},
           "levels_below_rooms": [], "stairs_through_floors": [], "levels": []}
    if not isinstance(interior, dict):
        return out
    below = levels_below_rooms(interior)
    out.update({"features": _features(interior, facts, place), "levels_below_rooms": below,
                "stairs_through_floors": stairs_through_floors(interior), "levels": _levels_with_rooms(interior)})
    basement = has_none.below_entrance(interior)
    if basement is None and below:
        lowest = below[0]
        basement = {"level": lowest["level"], "elevation": lowest["elevation"], "rooms": 0, "what": lowest["words"]}
    if basement is not None:
        out["basement_shown"] = basement
    if refused := has_none.not_taken(interior):
        out["has_none_not_used"] = refused
    if offered := none_readings.readings(interior):
        out["none_readings"] = offered
    return out
