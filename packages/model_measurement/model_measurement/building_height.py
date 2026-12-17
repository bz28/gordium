"""The building's height in feet above the grade plane, as the 2025 Building Code of New York State measures it for
Table 504.3 (allowable building height in feet above grade plane), bounded from the model: never one figure the model
can't show, only the most and the least it can be (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, B3 part 3).
Engineer-written, plain code, no AI (CLAUDE.md principle 6).

    bounds(site, description, ground) -> {"measures": {most_ft, least_ft}, "not_measured": {name: why}, "more": {...}}

The law (BCNYS 202):
- HEIGHT, BUILDING (p.49 line 29): "The vertical distance from grade plane to the average height of the highest roof
  surface."
- GRADE PLANE (p.48 lines 35-38): "A reference plane representing the average of finished ground level adjoining the
  building at exterior walls. Where the finished ground level slopes away from the exterior walls, the reference plane
  shall be established by the lowest points within the area between the building and the lot line or, where the lot
  line is more than 6 feet (1829 mm) from the building, between the building and a point 6 feet (1829 mm) from the
  building."

What the model shows, and so the two bounds:
- `building_height_most_ft`, the most the height can be: the highest point of everything the site description sends
  as building (every wall, roof, floor, railing, column or panel, every building on the lot: a chimney, a parapet or a
  taller shed only ever raises it), less the lowest the grade plane can be. The average height of the highest roof
  surface is never above the highest point of the roof, and the roof is never above the highest point sent. The
  grade plane is an average of finished ground at the walls (or the lowest points beside them where the ground
  slopes away), so it is never below the lowest finished ground the architect states: the flat ground's elevation,
  and the lowest finished ground stated at an opening or an area well's floor (model_measurement.routes.story_place
  _stated_ground, the same ground the story places read). The ground is what the architect states
  (story_place.ground_of's): flat finished ground, or finished spot grades. Spot grades are samples, and where the
  ground slopes away the definition's second sentence sets the grade plane by its lowest points near the building;
  Gordium's reading, the one the story places rest on (story_place.SPOTS_READING), is that the ground between spot
  grades lies between their values, so the grade plane is never below the lowest finished spot (SPOTS_LOW, said with
  the measure for the architect to confirm), but only where the spots surround the building 6 ft out: the outline
  of every part sent, widened by 6 ft, lies within the spots' own outline, so every point of ground the grade plane
  is set from lies between spots (review rounds 1 to 3: spots along one wall, around a shed far off, or beside each
  side but far from a corner or a courtyard, said nothing of the ground there). Flat ground only assumed by the host isn't the architect's word
  (ground_of's own refusal).
- `building_height_least_ft`, the least it can be: the lowest point of any roof the model draws as a roof (Revit's
  Roofs) less the highest the grade plane can be (the flat ground, or the highest finished spot: story_place's
  SPOTS_READING). The highest roof surface is one of the roofs, and its average height is never below its own lowest
  point, so never below the lowest point of any roof (review round 1: a story's floor is no bound, a loft may stand
  above a sloped roof's average). Not measured without a roof drawn as one (a Rhino massing has none).

`most` rests on the roof being drawn whole and read exactly, Gordium's reading being that the model draws the roof
as a roof (Revit's Roofs; a Rhino Building layer solid is the massing, roof and all). Only the roof's own points must
be exact: any other part read short (a curved railing, a door drawn coarser) can only lower the highest point of the
rest, never below the roof's. So it is not measured where:
- the inventory isn't complete, or anything is unsent but an element Revit gives no geometry at all (nothing drawn:
  it stands nowhere), a linked model, a geometry that failed or one of another kind may be the roof;
- a Revit model draws no roof, or a roof part (or a Rhino building) has a problem of its own (a curved surface may
  rise above its points; a nested family that gave nothing may be bigger than its faces);
- an object touching the building that could be part of it was left out, other than one that can never be its roof
  (NEVER_ROOF: furniture, fixtures, equipment, ceilings, foundations, framing, railings' parts, stair and railing
  supports, the ground and site pieces, sweeps, fascias, gutters); a generic model may be a roof drawn as one, so it is
  never passed over.
Both are in feet, in the site description's coordinates (the Revit reader sends the site and the interior in the same
shared coordinates, and the ground facts in them too).
"""

import math

from model_measurement.interior.read import Reader
from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes.stops import Stop as RouteStop
from model_measurement.routes.story_place import _stated_ground

FT = 12.0                                  # inches in a foot (the interior reader reads lengths in inches)
SLOPE_REACH = 6.0                          # ft: 202 GRADE PLANE's "a point 6 feet (1829 mm) from the building"
SPOTS_LOW = ("Gordium's reading: the ground between spot grades lies between their values (the usual surveying "
             "reading), so the grade plane is never below the lowest finished spot grade ({low}), even where the "
             "ground slopes away (202 GRADE PLANE's lowest points near the building)")
MOST = "building_height_most_ft"
LEAST = "building_height_least_ft"
NAMES = (MOST, LEAST)
ROOF_LAYERS = ("Roofs",)                   # the Revit reader's layer for a roof (its category's name)
NO_GEOMETRY = " element with no geometry"  # the Revit reader's unsent kind for an element Revit gives nothing for
# Revit categories (a left-out object's layer) that are never a building's roof: inside it, under it, or hung on it
NEVER_ROOF = frozenset({
    "Furniture", "Furniture Systems", "Casework", "Plumbing Fixtures", "Lighting Fixtures", "Electrical Fixtures",
    "Electrical Equipment", "Mechanical Equipment", "Specialty Equipment", "Ceilings", "Structural Foundations",
    "Structural Framing", "Balusters", "Top Rails", "Handrails", "Runs", "Landings", "Topography", "Toposolid",
    "Pads", "Site", "Planting", "Parking", "Wall Sweeps", "Fascias", "Gutters", "Supports"})

WHY = {
    "no_site": "the model's building parts weren't sent (no site description)",
    "inventory": "the model's building parts weren't all sent",
    "unsent": "a building part couldn't be read ({kind}), so a higher part may be missing",
    "left_out": "objects touching the building were left out ({names}), so a higher part may be missing",
    "building_problem": "the roof may rise above its points as read ({why})",
    "no_parts": "no building part was sent",
    "no_roof": "no roof is drawn (Revit's Roofs), so the roof's height isn't shown",
    # its own words, never story_place's "flat ground" (round 1 of the Stack B eval fixes: Revit can't state flat
    # ground, so a Revit 504.3 row never asks for it); a host's other reason the ground isn't read is said beside them
    "no_ground": "no finished ground is stated: finished spot grades placed around the building 6 ft out are needed{why}, "
                 "so the grade plane's lowest end isn't known",
    "spots_bare": "the finished spot grades don't surround the building 6 ft out (202 GRADE PLANE's lowest points "
                  "within 6 ft where the ground slopes away): the ground there, and the grade plane's lowest end, "
                  "aren't known",
    "no_roof_low": "no roof is drawn as one (Revit's Roofs), so the lowest the highest roof can be isn't shown",
    "ground_openings": "the finished ground stated at an opening can't be read",
    "ground_disagrees": "finished ground stated at an opening ({high}) is above the flat ground stated ({flat})",
    "units": "the interior description's units can't be read",
    "no_grade_top": "no finished ground is stated: finished spot grades placed around the building 6 ft out are "
                    "needed{why}, so the grade plane's highest end isn't known",
}


# story_place.ground_of's reasons that no ground at all is stated ("flat ground, or spot grades at the walls"): never
# said in building_height's own words (above)
NO_GROUND_SAID = (RouteStop("no_ground").reason, "none stated")


def bounds(site, description, ground) -> dict:
    """The building height's two bounds in feet (module words): {"measures": {name: feet}, "not_measured": {name: why},
    "more": {"top_ft", "grade_low_ft", "grade_high_ft", "top_story_ft"}}. `site`: the check's site description (its
    buildings in feet), or None; `description`: the interior description (its levels in its own units); `ground`:
    story_place.ground_of's for the check's lot facts."""
    out = {"measures": {}, "not_measured": {}, "more": {}}
    reader = _reader(description)
    low, high, why_low, why_high = _grade(ground, description, reader, site)
    top, why_top = _top(site)
    story, why_story = _roof_low(site) if not why_top else (None, why_top)
    if why_top or why_low:
        out["not_measured"][MOST] = why_top or why_low
    else:
        out["measures"][MOST] = round(top - low, 4)
    if why_story or why_high:
        out["not_measured"][LEAST] = why_story or why_high
    else:
        out["measures"][LEAST] = round(max(story - high, 0.0), 4)
    for name, value in (("top_ft", top), ("grade_low_ft", low), ("grade_high_ft", high), ("roof_low_ft", story)):
        if value is not None:
            out["more"][name] = round(value, 4)
    if isinstance(ground, dict) and "spots" in ground and low is not None:
        out["more"]["reading"] = SPOTS_LOW.format(low=f"{low:g} ft")
    if MOST in out["measures"] and LEAST in out["measures"] and out["measures"][LEAST] > out["measures"][MOST]:
        # the lowest roof above the highest point sent can't be: neither is kept
        out = {"measures": {}, "not_measured": {n: "the roofs and the ground read don't agree" for n in NAMES},
               "more": out["more"]}
    return out


def _reader(description):
    units = description.get("units") if isinstance(description, dict) else None
    try:
        return Reader(units) if isinstance(units, str) else None
    except (KeyError, TypeError):
        return None


def _number(v) -> bool:
    try:
        return isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v)
    except OverflowError:
        return False


def _top(site) -> tuple:
    """The highest point of every building part the site sends, in feet, or (None, why)."""
    if not isinstance(site, dict) or not isinstance(site.get("buildings"), list):
        return None, WHY["no_site"]
    if site.get("inventory_complete") is not True:
        return None, WHY["inventory"]
    for u in site.get("unsent") or []:
        kind = u.get("kind") if isinstance(u, dict) else None
        if not isinstance(kind, str) or not kind.endswith(NO_GEOMETRY):
            return None, WHY["unsent"].format(kind=kind if isinstance(kind, str) else "an object")
    held = {}                        # each kind of object that may hide a higher part, counted (the Stack B eval: the
    for o in site.get("left_out") or []:              # first one sent was named alone, a railing's Supports)
        if not isinstance(o, dict) or (o.get("touching") is not False and o.get("could_be_building") is not False
                                       and o.get("layer") not in NEVER_ROOF):
            name = (o.get("layer") or o.get("name") or o.get("id")) if isinstance(o, dict) else None
            name = name if isinstance(name, str) and name else "unnamed objects"
            held[name] = held.get(name, 0) + 1
    if held:
        names = ", ".join(f"{k} ({n})" for k, n in sorted(held.items(), key=lambda x: (-x[1], x[0])))
        return None, WHY["left_out"].format(names=names)
    parts = [b for b in site["buildings"] if isinstance(b, dict)]
    if len(parts) != len(site["buildings"]) or not parts:
        return None, WHY["no_parts"]
    host = ((site.get("host") or {}).get("name") or "") if isinstance(site.get("host"), dict) else ""
    revit = host.lower() == "revit"
    if revit and not any(b.get("layer") in ROOF_LAYERS for b in parts):
        return None, WHY["no_roof"]
    for b in parts:
        if b.get("problems") and (not revit or b.get("layer") in ROOF_LAYERS):
            p = b["problems"][0]
            why = p if isinstance(p, str) else p.get("code") if isinstance(p, dict) else None
            return None, WHY["building_problem"].format(why=why or "a problem of its own")
    zs = []
    for b in parts:
        for f in b.get("faces") or []:
            for p in (f.get("points") if isinstance(f, dict) else None) or []:
                if not (isinstance(p, (list, tuple)) and len(p) == 3 and _number(p[2])):
                    return None, WHY["no_parts"]
                zs.append(float(p[2]))
    if not zs:
        return None, WHY["no_parts"]
    return max(zs), None


def _grade(ground, description, reader, site=None) -> tuple:
    """(lowest, highest the grade plane can be, in feet, why the lowest isn't known, why the highest isn't)."""
    ground = ground if isinstance(ground, dict) else {"none": "none stated"}
    if "none" in ground:
        why = str(ground["none"])
        why = "" if why in NO_GROUND_SAID else f" ({why})"    # nothing stated: never story_place's words for it
        return None, None, WHY["no_ground"].format(why=why), WHY["no_grade_top"].format(why=why)
    stated = _stated_ground(description, reader) if reader is not None else None
    if stated is None:
        return None, None, WHY["ground_openings"], WHY["ground_openings"]
    stated = [g / FT for g in stated]
    if "flat" in ground:
        flat = float(ground["flat"])
        if any(g > flat + 1 / 192 for g in stated):            # 1/16 in to spare, as the story places
            why = WHY["ground_disagrees"].format(high=f"{max(stated):g} ft", flat=f"{flat:g} ft")
            return None, None, why, why
        return min([flat] + stated), flat, None, None
    spots = [p for p in ground.get("spots") or [] if isinstance(p, (list, tuple)) and len(p) == 3 and _number(p[2])]
    if not spots or len(spots) != len(ground.get("spots") or []):
        why = "the spot grades can't be read: the grade plane's lowest end isn't known"
        return None, None, why, WHY["no_grade_top"].format(why="spot grades that can't be read")
    high = max(float(p[2]) for p in spots)
    if any(g > high + 1 / 192 for g in stated):
        why = WHY["ground_disagrees"].format(high=f"{max(stated):g} ft", flat=f"{high:g} ft")
        return None, None, why, why
    bare = _sides_bare(site, spots)
    if bare:
        return None, high, WHY["spots_bare"], None
    return min([float(p[2]) for p in spots] + stated), high, None, None


def _sides_bare(site, spots) -> int | None:
    """Whether the spot grades hold the ground the grade plane is set from (review round 3): every point of ground
    beside the building, and within 6 ft of it where the ground slopes away (202 GRADE PLANE's second sentence), lies
    inside the spots' own outline (their convex hull), so under Gordium's reading (the ground between spot grades lies
    between their values) none is below the lowest spot. Tested on the outline of every part sent (its convex hull,
    a courtyard, a notch, a balcony and an eave all within it) widened by SLOPE_REACH. 0 where it holds; else 1 (none
    read) or the number of the widened outline's corners outside the spots' outline."""
    from shapely.geometry import MultiPoint, Point
    pts = [(float(p[0]), float(p[1])) for b in (site or {}).get("buildings") or [] if isinstance(b, dict)
           for f in b.get("faces") or [] if isinstance(f, dict) for p in f.get("points") or []
           if isinstance(p, (list, tuple)) and len(p) == 3 and _number(p[0]) and _number(p[1])]
    at = [(float(p[0]), float(p[1])) for p in spots if _number(p[0]) and _number(p[1])]
    if len(pts) < 3 or len(at) < 3:
        return 1
    reach = MultiPoint(pts).convex_hull.buffer(SLOPE_REACH, join_style="mitre")    # square corners: never short
    held = MultiPoint(at).convex_hull.buffer(1 / 192)
    if held.geom_type != "Polygon":
        return 1
    return sum(1 for c in reach.exterior.coords[:-1] if not held.contains(Point(c)))


def _roof_low(site) -> tuple:
    """The lowest point of every part on the Roofs layer, in feet, or (None, why)."""
    zs = [float(p[2]) for b in (site or {}).get("buildings") or [] if isinstance(b, dict) and b.get("layer") in ROOF_LAYERS
          for f in b.get("faces") or [] if isinstance(f, dict) for p in f.get("points") or []
          if isinstance(p, (list, tuple)) and len(p) == 3 and _number(p[2])]
    return (min(zs), None) if zs else (None, WHY["no_roof_low"])
