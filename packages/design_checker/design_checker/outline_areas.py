"""A story's floor areas withheld where a room lies outside its outline (GOD-173).

The routes measure a story's building area (`story_building_area`, 202 AREA, BUILDING: within its exterior walls) and
its gross floor area (`story_gross_floor_area`, 202 FLOOR AREA, GROSS: within the inside perimeter of its exterior
walls) from the story's outlines. Where a room lies partly or wholly outside the inner outline (the routes'
`rooms_outside_outline`, GOD-172), or where a room on the plan or an enclosed space with no room drawn in it has no
outline that can be read (`rooms_shape_unread`, GOD-173), the outline may not hold the whole story, so either area may be too small, and an area limit could pass on a story that doesn't fit it:
the 2025 Building Code of New York State's Table 506.2 (the allowable area per story, against the building area) and
508.2.3 (accessory occupancies at most 10 percent of the story, against the gross floor area), and IBC 2009 508.2.1
(the same, against the building area: Maine's flag). Neither area is given then: each is not measured, its reason
naming the rooms, so every rule reading it needs review (never a pass).

The occupant loads are worked out first (occupant_load.apply, which reads the gross floor area beside the same signal and
withholds its own figures, GOD-172), so this runs after them, on the parts the rules read."""

from model_measurement.routes import ROOMS_OUTSIDE, ROOMS_SHAPE_UNREAD

AREAS = ("story_building_area", "story_gross_floor_area")
# the outline's figures taken out, kept in the story's `more` for what explains a figure worked from them (G-001 says a
# story's upper occupant load is 1004.5.1's 7 sq ft over its gross floor area), never for a rule
WITHHELD = "areas_withheld"

TOO_SMALL = "the story's area, measured from that outline, may be too small"
WORDS = ("{names} {lie} partly or wholly outside the story's inner outline (its exterior walls' inside faces), so "
         + TOO_SMALL + ": draw the outline at the exterior walls' inside faces, or check {its} boundary")
SHAPE_WORDS = ("{names} {has} no outline that can be read, so whether the story's inner outline holds {them} isn't "
               "known and " + TOO_SMALL + ": check {its} boundary")
UNREAD_WORDS = "{why}, so " + TOO_SMALL


def named(names) -> str:
    """The rooms named: the first three, then how many more."""
    names = list(names)
    return ", ".join(names[:3]) + (f" and {len(names) - 3} more" if len(names) > 3 else "")


def words(outside, unread=()) -> str:
    """Why the story's areas aren't given: the rooms outside its inner outline, named, or why that couldn't be read
    (the routes' own words); and the rooms whose shape isn't read, named."""
    said = []
    if isinstance(outside, str):
        said.append(UNREAD_WORDS.format(why=outside))
    elif outside:
        many = len(outside) > 1
        said.append(WORDS.format(names=named(outside), lie="lie" if many else "lies", its="their" if many else "its"))
    if unread:
        many = len(unread) > 1
        said.append(SHAPE_WORDS.format(names=named(unread), has="have" if many else "has",
                                       them="them" if many else "it", its="their" if many else "its"))
    return "; ".join(said)


def withhold(parts: dict) -> None:
    """Each story with a room outside its inner outline, or one whose shape isn't read: its building and gross floor
    areas (a value or two readings) taken out and set not measured, saying which rooms."""
    for story in parts.get("story") or []:
        more = story.get("more") or {}
        outside, unread = more.get(ROOMS_OUTSIDE), more.get(ROOMS_SHAPE_UNREAD)
        if not outside and not unread:
            continue
        why = words(outside, unread or ())
        kept = story.setdefault("more", {}).setdefault(WITHHELD, {})
        for m in AREAS:
            if m in (story.get("measures") or {}):
                kept[m] = story["measures"][m]
            (story.get("measures") or {}).pop(m, None)
            (story.get("readings") or {}).pop(m, None)
            story.setdefault("not_measured", {})[m] = why
