"""The most dwelling units and sleeping units a Group R-2 building can contain, a building measure for BCNYS 907.2.9.1's
third condition (GOD-93): "3. The building contains more than 16 dwelling units or sleeping units." Plain code, no AI.

    units_at_most(parts, levels, building, values) -> {"measures": {UNITS_MOST: n}, "not_measured", "more"}

An upper bound, from what the architect states, never from a count Gordium works out on its own reading:
- the units are all dwelling units: the building is Group R-2 alone (`occupancy_groups` ["R-2"]: no Group R-1, R-3,
  R-4 or I-1 whose sleeping or dwelling units the count would miss) and states its Group R-2 units are all dwelling
  units (Gordium: R-2 sleeping units, `r2_sleeping_units` false), so the building contains no sleeping unit;
- and every story's dwelling units are counted from the rooms' unit marks (routes/dwelling_units.py
  `story_dwelling_units`, said with the architect's statement, MARKED), added over every level of the model (the
  routes' building level facts: every level listed): a unit on two stories is counted twice, never less. A story
  counted on Gordium's own grouping (rests_on: a reading to confirm) is no statement: then nothing is measured. The
  marks are what bound it: the model holds the building, while a lot's stated count may hold less (Gordium: Dwelling
  units is this lot's units, and a building may stand on more than one lot: BCNYS 706.1.1 exception 2, lot lines
  with no party wall; review round 2 of #573);
- and where the project states more (Gordium: Dwelling units, or Gordium: Units in the attached building), the larger
  stands (never kinder).
A rule may be set aside on it, never failed: it is a ceiling."""

UNITS_MOST = "dwelling_units_at_most"
UNITS_FACT = "story_dwelling_units"            # routes/__init__.py's UNITS_FACT, each story's count
MARKED_KEY = "architect_stated"                 # where a story's count is said to rest on the architect's unit marks
WORDS = "units_words"                           # the building measure's words (egress.MEASURED_WORDS)
SAID = ("the building contains at most {n} dwelling units ({how}) and no sleeping units (Gordium: R-2 sleeping "
        "units: all dwelling units)")
FROM_STATED = "{n} as {mark} states"
# the counts the project states that may raise it, never lower it: (fact, its mark)
STATED_COUNTS = (("dwelling_units", "Gordium: Dwelling units"),
                 ("attached_units_in_building", "Gordium: Units in the attached building"))
FROM_MARKS = "{n} counted from the rooms' unit marks (Gordium: Unit), each story's added: {each}"
NOT = {
    "groups": "the building isn't stated Group R-2 alone, so its sleeping units (Groups R-1, R-4, I-1) or other "
              "dwelling units aren't counted",
    "sleeping": "the building doesn't state its Group R-2 units are all dwelling units (Gordium: R-2 sleeping units), "
                "so it may contain sleeping units",
    "count": "the dwelling units aren't counted on every story from the rooms' unit marks (Gordium: Unit)",
}


def _count(v) -> bool:
    return isinstance(v, int) and not isinstance(v, bool) and v >= 0


def _marked_sum(parts: dict, levels: dict | None):
    """(the stories' units added, the words) where every level of the model has a story part whose count rests on the
    unit marks; else (None, None)."""
    lv = levels if isinstance(levels, dict) else {}
    above = (lv.get("measures") or {}).get("stories_above_lowest_at_most")
    ids = (lv.get("more") or {}).get("level_ids")
    if not _count(above) or not isinstance(ids, list) or len(ids) != above + 1:
        return None, None
    stories = {s.get("id"): s for s in (parts or {}).get("story") or [] if isinstance(s, dict)}
    total, each = 0, []
    for lid in ids:
        s = stories.get(lid)
        n = ((s or {}).get("measures") or {}).get(UNITS_FACT)
        if s is None or not _count(n) or UNITS_FACT not in ((s.get(MARKED_KEY) or {})):
            return None, None
        total += n
        each.append(f"{s.get('name') or lid}: {n}")
    return total, "; ".join(each)


def units_at_most(parts: dict, levels: dict | None, building: dict | None, values: dict | None) -> dict:
    """The building measure (the module's words)."""
    out = {"measures": {}, "not_measured": {}, "more": {}}
    b = building if isinstance(building, dict) else {}
    v = values if isinstance(values, dict) else {}
    groups = b.get("occupancy_groups", v.get("occupancy_groups"))
    if groups != ["R-2"]:
        out["not_measured"][UNITS_MOST] = NOT["groups"]
        return out
    if b.get("r2_sleeping_units", v.get("r2_sleeping_units")) is not False:
        out["not_measured"][UNITS_MOST] = NOT["sleeping"]
        return out
    marked, each = _marked_sum(parts, levels)
    if marked is None:
        out["not_measured"][UNITS_MOST] = NOT["count"]
        return out
    found = [(marked, FROM_MARKS.format(n=marked, each=each))]
    found += [(v[k], FROM_STATED.format(n=v[k], mark=mark)) for k, mark in STATED_COUNTS if _count(v.get(k))]
    n = max(x for x, _ in found)
    out["measures"][UNITS_MOST] = n
    out["more"][WORDS] = SAID.format(n=n, how="; ".join(w for _, w in found))
    return out
