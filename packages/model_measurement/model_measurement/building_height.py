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
  the measure for the architect to confirm), but only where the spots surround the building: every side of its
  footprint (its walls' and floors' plan, a courtyard's walls too) has a spot within SPOT_REACH outside it, and its
  parts stand together, as the story places ask (review rounds 1 and 2: spots along one wall, or around a shed far
  off, say nothing of the ground beside the others). Flat ground only assumed by the host isn't the architect's word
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
  (NEVER_ROOF: furniture, fixtures, equipment, ceilings, foundations, framing, railings' parts, the ground and site
  pieces, sweeps, fascias, gutters); a generic model may be a roof drawn as one, so it is never passed over.
Both are in feet, in the site description's coordinates (the Revit reader sends the site and the interior in the same
shared coordinates, and the ground facts in them too).
"""

import math

from model_measurement.interior.read import Reader
from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes.story_place import _stated_ground

FT = 12.0                                  # inches in a foot (the interior reader reads lengths in inches)
SPOT_REACH = 2.0                           # ft: a spot this close to a side of the footprint is the ground there
                                           # (story_place.SPOT_REACH, 24 in)
SIDE_LEAST = 1.0                           # ft: a side of the footprint shorter than this is a corner's, not a wall's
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
    "Pads", "Site", "Planting", "Parking", "Wall Sweeps", "Fascias", "Gutters"})

WHY = {
    "no_site": "the model's building parts weren't sent (no site description)",
    "inventory": "the model's building parts weren't all sent",
    "unsent": "a building part couldn't be read ({kind}), so a higher part may be missing",
    "left_out": "an object touching the building was left out ({name}), so a higher part may be missing",
    "building_problem": "the roof may rise above its points as read ({why})",
    "no_parts": "no building part was sent",
    "no_roof": "no roof is drawn (Revit's Roofs), so the roof's height isn't shown",
    "no_ground": "no finished ground is stated, flat or as spot grades ({why}): the grade plane's lowest end isn't known",
    "spots_bare": "{count} side(s) of the building have no finished spot grade beside them: the ground there, and the "
                  "grade plane's lowest end, aren't known",
    "no_roof_low": "no roof is drawn as one (Revit's Roofs), so the lowest the highest roof can be isn't shown",
    "ground_openings": "the finished ground stated at an opening can't be read",
    "ground_disagrees": "finished ground stated at an opening ({high}) is above the flat ground stated ({flat})",
    "units": "the interior description's units can't be read",
    "no_grade_top": "no finished ground is stated ({why}): the grade plane's highest end isn't known",
}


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
    for o in site.get("left_out") or []:
        if not isinstance(o, dict) or (o.get("touching") is not False and o.get("could_be_building") is not False
                                       and o.get("layer") not in NEVER_ROOF):
            name = (o.get("name") or o.get("layer") or o.get("id")) if isinstance(o, dict) else None
            return None, WHY["left_out"].format(name=name or "an object")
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
        return None, high, WHY["spots_bare"].format(count=bare), None
    return min([float(p[2]) for p in spots] + stated), high, None, None


# the parts whose plan is the building's own outline on a Revit site (its walls and floors, a curtain wall's panels and
# mullions, its columns): never a roof's eaves, a railing or a stair, which stand past or within the walls
FOOTPRINT_LAYERS = ("Walls", "Floors", "Curtain Panels", "Curtain Wall Mullions", "Structural Columns")


def _sides_bare(site, spots) -> int | None:
    """How many sides of the building's footprint have no spot grade within SPOT_REACH outside them (review round 2):
    the footprint is the plan of its walls and floors together (every part of a Rhino site, its massing), each part's
    own outline from above, so a courtyard open to the sky is a hole whose walls ask a spot too, and a roof's eaves
    never hide a spot under them. Parts standing apart (a shed, a garden wall) are refused as the story places refuse
    them: the ground between them isn't the building's. 1 where there's no footprint to read."""
    from shapely.geometry import LineString, MultiPoint, Point
    from shapely.ops import unary_union
    host = (site or {}).get("host") if isinstance(site, dict) else None
    revit = isinstance(host, dict) and str(host.get("name") or "").lower() == "revit"
    shapes = []
    for b in (site or {}).get("buildings") or []:
        if not isinstance(b, dict) or (revit and b.get("layer") not in FOOTPRINT_LAYERS):
            continue
        pts = [(float(p[0]), float(p[1])) for f in b.get("faces") or [] if isinstance(f, dict)
               for p in f.get("points") or [] if isinstance(p, (list, tuple)) and len(p) == 3
               and _number(p[0]) and _number(p[1])]
        hull = MultiPoint(pts).convex_hull if len(pts) >= 3 else None
        if hull is not None and hull.geom_type == "Polygon":
            shapes.append(hull.buffer(1 / 96))            # 1/8 in: parts drawn touching are one
    if not shapes:
        return 1
    footprint = unary_union(shapes).simplify(1 / 48)
    if footprint.geom_type != "Polygon":
        return 1                                           # parts apart: not one building's ground
    rings = [footprint.exterior, *footprint.interiors]
    sides = [LineString([a, b]) for r in rings for a, b in zip(r.coords, r.coords[1:]) if math.dist(a, b) >= SIDE_LEAST]
    inside = footprint.buffer(-1 / 192)
    at = [Point(float(p[0]), float(p[1])) for p in spots if _number(p[0]) and _number(p[1])]
    return sum(1 for side in sides if not any(side.distance(q) <= SPOT_REACH and not inside.contains(q) for q in at))


def _roof_low(site) -> tuple:
    """The lowest point of every part on the Roofs layer, in feet, or (None, why)."""
    zs = [float(p[2]) for b in (site or {}).get("buildings") or [] if isinstance(b, dict) and b.get("layer") in ROOF_LAYERS
          for f in b.get("faces") or [] if isinstance(f, dict) for p in f.get("points") or []
          if isinstance(p, (list, tuple)) and len(p) == 3 and _number(p[2])]
    return (min(zs), None) if zs else (None, WHY["no_roof_low"])
