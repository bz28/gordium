"""A story's floor areas withheld where a room lies outside its outline (GOD-173).

The routes measure a story's building area (`story_building_area`, 202 AREA, BUILDING: within its exterior walls) and
its gross floor area (`story_gross_floor_area`, 202 FLOOR AREA, GROSS: within the inside perimeter of its exterior
walls) from the story's outlines. Where a room lies partly or wholly outside the inner outline (the routes'
`rooms_outside_outline`, GOD-172), the outline doesn't hold the whole story, so either area may be too small, and an
area limit could pass on a story that doesn't fit it: the 2025 Building Code of New York State's Table 506.2 (the
allowable area per story, against the building area) and 508.2.3 (accessory occupancies at most 10 percent of the
story, against the gross floor area), and IBC 2009 508.2.1 (the same, against the building area: Maine's flag). Neither
area is given then: each is not measured, its reason naming the rooms, so every rule reading it needs review (never a
pass).

The occupant loads are worked out first (occupant_load.apply, which reads the gross floor area beside the same signal and
withholds its own figures, GOD-172), so this runs after them, on the parts the rules read."""

from model_measurement.routes import ROOMS_OUTSIDE

AREAS = ("story_building_area", "story_gross_floor_area")

WORDS = ("{names} {lie} partly or wholly outside the story's inner outline (its exterior walls' inside faces), so the "
         "outline doesn't hold the whole story and its floor area, measured from that outline, may be too small")
UNREAD_WORDS = "{why}, so the story's floor area, measured from its outline, may be too small"


def words(outside) -> str:
    """Why the story's floor areas aren't given: the rooms outside its inner outline, named (a few, then how many more),
    or why that couldn't be read (the routes' own words)."""
    if isinstance(outside, str):
        return UNREAD_WORDS.format(why=outside)
    names = list(outside)
    said = ", ".join(names[:3]) + (f" and {len(names) - 3} more" if len(names) > 3 else "")
    return WORDS.format(names=said, lie="lie" if len(names) > 1 else "lies")


def withhold(parts: dict) -> None:
    """Each story with a room outside its inner outline: its building and gross floor areas (a value or two readings)
    taken out and set not measured, saying which rooms."""
    for story in parts.get("story") or []:
        outside = (story.get("more") or {}).get(ROOMS_OUTSIDE)
        if not outside:
            continue
        why = words(outside)
        for m in AREAS:
            (story.get("measures") or {}).pop(m, None)
            (story.get("readings") or {}).pop(m, None)
            story.setdefault("not_measured", {})[m] = why
