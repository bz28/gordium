"""A story's floor areas withheld where a room lies outside its outline (GOD-173).

The routes measure a story's building area (`story_building_area`, 202 AREA, BUILDING: within its exterior walls) and
its gross floor area (`story_gross_floor_area`, 202 FLOOR AREA, GROSS: within the inside perimeter of its exterior
walls) from the story's outlines. Where a room lies partly or wholly outside the inner outline (the routes'
`rooms_outside_outline`, GOD-172), or where a room on the plan or an enclosed space with no room drawn in it has no
outline that can be read (`rooms_shape_unread`, GOD-173), or where one is on no story of the building at all
(`rooms_on_no_story`, on every story: its level missing or not one of the stories, review round 5), the outline may
not hold the whole story, so either area
may be too small, and an area limit could pass on a story that doesn't fit it: the 2025 Building Code of New York
State's Table 506.2 (the allowable area per story, against the building area) and 508.2.3 (accessory occupancies at
most 10 percent of the story, against the gross floor area), and IBC 2009 508.2.1 (the same, against the building
area: Maine's flag). Neither area is given then: each is not measured, its reason naming the rooms, so every rule
reading it needs review (never a pass).

The occupant loads are worked out first (occupant_load.apply), so this runs after them, on the parts the rules read.
The loads read the gross floor area and `rooms_outside_outline` alone (GOD-172), withholding their own figures there:
a room whose shape isn't read, or one on no story, has no area counted in a story's rooms, so the area the loads
leave outside the rooms is never made smaller by it."""

from model_measurement.routes import ROOMS_ON_NO_STORY, ROOMS_OUTSIDE, ROOMS_SHAPE_UNREAD

AREAS = ("story_building_area", "story_gross_floor_area")
# the outline's figures taken out, kept in the story's `more` for what explains a figure worked from them (G-001 says a
# story's upper occupant load is 1004.5.1's 7 sq ft over its gross floor area), never for a rule
WITHHELD = "areas_withheld"

# the rooms and enclosed spaces named in brackets: an enclosed space's name is a sentence of its own ("An enclosed area
# on L1 has no Room (12.0 sq ft, around ...)", the Revit reader's), never the subject of this one (round 3)
TOO_SMALL = "the story's area, measured from that outline, may be too small"
WORDS = ("{who} ({names}) {lie} partly or wholly outside the story's inner outline (its exterior walls' inside faces), so "
         + TOO_SMALL + " (draw the outline at those faces, or check where {it_is} drawn)")
SHAPE_WORDS = ("{who} ({names}) {has} no outline that can be read, so whether the story's inner outline holds {them} "
               "isn't known and " + TOO_SMALL + " (redraw a room's floor as one closed shape; place a Room in an enclosed "
               "space)")
UNREAD_WORDS = "{why}, so " + TOO_SMALL
NOWHERE_WORDS = ("{who} ({names}) {is} on no story of the building ({level}), so whether the story's inner outline "
                 "holds {them} isn't known and " + TOO_SMALL + " (give {them} {story})")
ONE_OUTSIDE, MANY_OUTSIDE = "a room or enclosed space", "rooms or enclosed spaces"


def named(names) -> str:
    """The rooms named: the first three, then how many more."""
    names = list(names)
    return ", ".join(names[:3]) + (f" and {len(names) - 3} more" if len(names) > 3 else "")


def words(outside, unread=(), nowhere=()) -> str:
    """Why the story's areas aren't given: the rooms outside its inner outline, named, or why that couldn't be read
    (the routes' own words); the rooms whose shape isn't read, named; and those on no story, named."""
    said = []
    if isinstance(outside, str):
        said.append(UNREAD_WORDS.format(why=outside))
    elif outside:
        many = len(outside) > 1
        said.append(WORDS.format(names=named(outside), who=MANY_OUTSIDE if many else ONE_OUTSIDE,
                                 lie="lie" if many else "lies", it_is="they are" if many else "it is"))
    if unread:
        many = len(unread) > 1
        said.append(SHAPE_WORDS.format(names=named(unread), who=MANY_OUTSIDE if many else ONE_OUTSIDE,
                                       has="have" if many else "has", them="them" if many else "it"))
    if nowhere:
        many = len(nowhere) > 1
        said.append(NOWHERE_WORDS.format(names=named(nowhere), who=MANY_OUTSIDE if many else ONE_OUTSIDE,
                                         **({"is": "are", "them": "them", "story": "their stories' levels",
                                             "level": "their levels are missing or aren't among the stories"} if many
                                            else {"is": "is", "them": "it", "story": "its story's level",
                                                  "level": "its level is missing or isn't one of the stories"})))
    return "; ".join(said)


def withhold(parts: dict) -> None:
    """Each story with a room outside its inner outline, one whose shape isn't read, or one on no story: its building
    and gross floor areas (a value or two readings) taken out and set not measured, saying which rooms. An area the
    routes didn't measure keeps its own reason (no outline is given for it: never said "measured from that outline",
    round 6)."""
    for story in parts.get("story") or []:
        more = story.get("more") or {}
        outside, unread, nowhere = more.get(ROOMS_OUTSIDE), more.get(ROOMS_SHAPE_UNREAD), more.get(ROOMS_ON_NO_STORY)
        if not outside and not unread and not nowhere:
            continue
        why = words(outside, unread or (), nowhere or ())
        kept = story.setdefault("more", {}).setdefault(WITHHELD, {})
        for m in AREAS:
            measured = m in (story.get("measures") or {}) or m in (story.get("readings") or {})
            if not measured and (story.get("not_measured") or {}).get(m):
                continue                                 # not measured for its own reason: that reason stands
            if m in (story.get("measures") or {}):
                kept[m] = story["measures"][m]
            (story.get("measures") or {}).pop(m, None)
            (story.get("readings") or {}).pop(m, None)
            story.setdefault("not_measured", {})[m] = why
