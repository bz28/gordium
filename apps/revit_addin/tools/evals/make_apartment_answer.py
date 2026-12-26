"""Makes the Revit pane's four-unit apartment answer, the file the add-in's C# tests and the pane renders read
(apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/four_unit_apartment_check_answer.json).

It is the checker's own answer to Ben's 2026-11-23 trial request for that building
(test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json), so the pane is tested
on what an architect would see today. It is made, never committed (.gitignore): almost every rule change changed it,
and a committed copy made every waiting pull request conflict with each merge. CI makes it before `dotnet test`
(.github/workflows/ci.yml and windows.yml, the Revit client jobs); on a laptop, run this once before the C# tests and
again after pulling or changing rules (apps/revit_addin/README.md):

    python apps/revit_addin/tools/evals/make_apartment_answer.py

The pane renders (tools/pane_renders, which CI runs on every pull request that changes the pane: .github/workflows/
pane_renders.yml) also draw the twelve-unit test building's answer, made the same way from its Revit request
(test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment) and never committed either:

    python apps/revit_addin/tools/evals/make_apartment_answer.py twelve_unit

Each state law is published first (`python -m rule_format publish`'s ensure: a missing or stale certificate made
again), since a law with no current certificate gives no rules (rule_format/published.py, frozen) and the answer
would be the checker's without them. A law that can't be published, or a checker error, is never written as the
answer: the tool stops with why and leaves any earlier file as it was.
"""

from __future__ import annotations

import json
import os
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[4]
SITES = REPO / "test_data/test_sites/new_york/ithaca_city"
ANSWERS = REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers"
REQUEST = SITES / "four_unit_apartment/revit_check_site_request.json"
OUT = ANSWERS / "four_unit_apartment_check_answer.json"
# each building the tool answers, by the name given on its command line: (its Revit request, the answer file)
BUILDINGS = {
    "four_unit": (REQUEST, OUT),
    "twelve_unit": (SITES / "twelve_unit_apartment/revit_check_site_request.json",
                    ANSWERS / "twelve_unit_apartment_check_answer.json"),
    # the twelve-unit building's request with the building checklist left blank, as its 2026-11-29 marks left it
    # (UNSTATED): the pane renders rank the checklist by what each blank line would settle (renders 03f, 03m), which
    # the re-saved request, every line answered, no longer leaves to rank
    "twelve_unit_unstated": (SITES / "twelve_unit_apartment/revit_check_site_request.json",
                             ANSWERS / "twelve_unit_apartment_unstated_check_answer.json"),
    # the four-unit building's request stated as a one-family detached house of Group A-1 (GOD-12 item 4): the use and
    # the occupancy group disagree, so the checker decides no book and asks to correct one, saying why; the pane
    # renders draw that question with its reason (render 16c)
    "four_unit_use_conflict": (REQUEST, ANSWERS / "four_unit_use_conflict_check_answer.json"),
    # the four-unit building's request with each apartment's Gordium: Use taken off and its Gordium: Function Residential:
    # the checker reads each apartment's use (Other) from its Function and holds the rows on it until the architect
    # confirms; the pane renders draw "Confirm the readings" on such a result's page (render 16u)
    "four_unit_use_read": (REQUEST, ANSWERS / "four_unit_use_read_check_answer.json"),
    # the twelve-unit building's request with a spot grade beside each wall, as finished spot grades and as plain Spot
    # grades (GOD-241): the pane renders draw the grade line
    # under Details word for word as the checker says it for each (render 40g)
    "twelve_unit_finished_spots": (SITES / "twelve_unit_apartment/revit_check_site_request.json",
                                   ANSWERS / "twelve_unit_apartment_finished_spots_check_answer.json"),
    "twelve_unit_plain_spots": (SITES / "twelve_unit_apartment/revit_check_site_request.json",
                                ANSWERS / "twelve_unit_apartment_plain_spots_check_answer.json"),
    # the four-unit building's request with its "no ramps" tick held back by the add-in (has_none_held), and with the
    # claim sent twice, which the measuring refuses: the ramp rows say the statement isn't used and why (GOD-223;
    # renders 16h, 16i)
    "four_unit_ramp_held": (REQUEST, ANSWERS / "four_unit_ramp_held_check_answer.json"),
    "four_unit_ramp_refused": (REQUEST, ANSWERS / "four_unit_ramp_refused_check_answer.json"),
}


def _use_conflict(request: dict) -> dict:
    """The request with the use one_family_detached and the building's occupancy groups A-1 (Project Information's
    Gordium: Use and Gordium: Occupancy groups, as the add-in sends them: facts.use and interior.building)."""
    interior = dict(request.get("interior") or {})
    interior["building"] = {**(interior.get("building") or {}), "occupancy_groups": ["A-1"]}
    return {**request, "facts": {**request.get("facts", {}), "use": "one_family_detached"}, "interior": interior}


# the four apartments' rooms in the four-unit building's request, by their Revit UniqueIds (never by their names)
APARTMENT_ROOMS = frozenset(f"462e4f8b-65b0-401f-9d57-049536f7f2dc-{n}" for n in ("0005b7cc", "0005b7d5", "0005b7d7", "0005b7e0"))


def _use_read(request: dict) -> dict:
    """The request with each apartment (APARTMENT_ROOMS, by id) stated by its Gordium: Function, Residential, not its
    Gordium: Use, so the checker reads each one's use from the Function (model_measurement/routes/room_use.py: Other)
    and asks to confirm it."""
    interior = dict(request.get("interior") or {})
    rooms = [{k: v for k, v in r.items() if k != "use"} | {"function": "residential"}
             if isinstance(r, dict) and r.get("id") in APARTMENT_ROOMS else r for r in interior.get("rooms") or []]
    missing = APARTMENT_ROOMS - {r.get("id") for r in rooms if isinstance(r, dict)}
    if missing:
        raise CheckerFailed(f"the four-unit request no longer has the apartments' rooms {sorted(missing)}: update APARTMENT_ROOMS")
    interior["rooms"] = rooms
    return {**request, "interior": interior}


# the facts the twelve-unit's 2026-12-21 re-save stated that its 2026-11-29 marks left blank (GOD-105): the building
# checklist's lines, the type of construction and the two area facts (interior.building), and the "has none" ticks
UNSTATED = ("fire_rated_glazing", "special_fire_protectives", "smoke_barriers", "smoke_partitions", "elevators",
            "areas_of_refuge", "shafts_or_floor_openings", "exit_passageways", "horizontal_exits", "egress_balconies",
            "exterior_exit_stairways", "smoke_control_system", "special_rooms_or_uses", "special_interior_finishes",
            "special_door_hardware", "alternative_systems", "accessory_occupancies", "special_height_area_provisions",
            "unwalled_covered_areas", "smokeproof_enclosures", "construction_type")


def _unstated(request: dict) -> dict:
    """The request with UNSTATED's facts and every "has none" tick taken off: the checklist blank, nothing else changed."""
    interior = dict(request.get("interior") or {})
    interior["building"] = {k: v for k, v in (interior.get("building") or {}).items() if k not in UNSTATED}
    interior.pop("has_none", None)
    return {**request, "interior": interior}


def _spots(source: str):
    """The change giving the request's grade as spot grades the zoning grade plane reads in full: one 1 ft out from the
    middle of each wall of the building's footprint (the union of its level faces' outlines in plan), at the lowest
    wall's foot, from `source` (finished_spots or spot), facts.grade_from with it (as SiteReader sends them). None
    beyond the corners: Ithaca's grade plane counts a spot more than 2 ft from every wall as off the walls."""
    def change(request: dict) -> dict:
        from shapely.geometry import LineString, Point, Polygon
        from shapely.ops import unary_union
        faces = [f.get("points") or [] for b in request["site"]["buildings"] for f in b.get("faces") or []]
        pts = [p for f in faces for p in f]
        if not pts:
            raise CheckerFailed("the request has no building faces to place spot grades round")
        z = min(p[2] for p in pts)
        flat = [Polygon([(p[0], p[1]) for p in f]) for f in faces
                if len(f) >= 3 and max(p[2] for p in f) - min(p[2] for p in f) < 1e-6]
        plan = unary_union([g.buffer(0.01) for g in flat if g.is_valid and g.area > 0]).buffer(-0.01)
        if plan.is_empty:
            raise CheckerFailed("the request has no level faces to outline the building by in plan")
        from shapely.geometry.polygon import orient
        # counter-clockwise, so each wall's first normal points out of the building (round 4: a wing thinner than 1 ft)
        ring = orient(max(getattr(plan, "geoms", [plan]), key=lambda g: g.area), 1.0).exterior
        spots = []
        for a, c in zip(ring.coords, ring.coords[1:]):
            wall = LineString([a, c])
            if wall.length <= 1:
                continue
            mid = wall.interpolate(0.5, normalized=True)
            dx, dy = (c[1] - a[1]) / wall.length, -(c[0] - a[0]) / wall.length       # outward (the ring's turn)
            # the side outside the building, nearer in where a notch narrower than 2 ft leaves no room 1 ft out
            out = next((q for d in (1.0, 0.5, 0.25, 0.1) for q in (Point(mid.x + d * dx, mid.y + d * dy),
                                                                    Point(mid.x - d * dx, mid.y - d * dy))
                        if not plan.buffer(1e-6).contains(q)), None)
            if out is None:
                raise CheckerFailed(f"no ground beside the wall at ({mid.x:g}, {mid.y:g}) to place a spot grade on")
            spots.append([out.x, out.y, z])
        if not spots:
            raise CheckerFailed("the building's outline has no wall longer than 1 ft to place spot grades beside")
        return {**request, "site": {**request["site"], "grade": {"source": source, "points": spots}},
                "facts": {**request.get("facts", {}), "grade_from": source}}
    return change


# the "no ramps" tick the pane renders draw not used (GOD-223), in the add-in's words for a tick it holds back
RAMP_HELD_WHY = 'generic model "Ramp Box" may be a stair, ramp or ladder (mark it Gordium: Not a stair if it isn\'t one)'
RAMP_CLAIM = {"kind": "ramp", "source": "ticked by the architect (Gordium: This house has no ramps: Yes, on Project "
                                        "Information); no Ramp elements in the model"}


def _ramp_held(request: dict) -> dict:
    """The request with the "no ramps" tick held back by the add-in (`has_none_held`: words only, never a claim)."""
    interior = dict(request.get("interior") or {})
    interior["has_none_held"] = [{"kind": "ramp", "why": RAMP_HELD_WHY}]
    return {**request, "interior": interior}


def _ramp_refused(request: dict) -> dict:
    """The request with the "no ramps" claim sent twice, which the measuring refuses (has_none_twice)."""
    interior = dict(request.get("interior") or {})
    interior["has_none"] = [*(interior.get("has_none") or []), dict(RAMP_CLAIM), dict(RAMP_CLAIM)]
    return {**request, "interior": interior}


# a building whose request is a changed copy of another's, by its name: the change
CHANGES = {"four_unit_use_conflict": _use_conflict, "four_unit_use_read": _use_read, "twelve_unit_unstated": _unstated,
           "four_unit_ramp_held": _ramp_held, "four_unit_ramp_refused": _ramp_refused,
           "twelve_unit_finished_spots": _spots("finished_spots"), "twelve_unit_plain_spots": _spots("spot")}


class CheckerFailed(RuntimeError):
    """The checker answered the request with an error, not a result, or a rulebook (a state law or a zoning district) couldn't be published."""


def own_checkout() -> None:
    """Refuses a checker of another checkout: Python imports Gordium from wherever it is installed (a worktree run with
    the main clone's venv and no PYTHONPATH imports the main clone's), which would publish that checkout's laws and
    write its answer here, the rules of another branch, with nothing saying so (merge review of PR #266). The shared
    check every recorder makes (rule_format/own_checkout.py, GOD-185)."""
    from rule_format.own_checkout import other_checkouts
    found = other_checkouts(__file__)
    if found:
        raise CheckerFailed(f"Gordium's code is not from this checkout ({REPO}): {'; '.join(found)}. Set PYTHONPATH to "
                            "this checkout's packages, or pip install -e it")


def text(request: dict, answer=None, publish=None, name: str = REQUEST.name) -> str:
    """The answer file's text: the checker's answer as the worker writes it (indent 1, UTF-8 kept), after every state
    law is published (`publish`: what couldn't be, as rule_format.published.ensure gives it). The checker and the
    publisher, when not given, are this checkout's (own_checkout)."""
    if publish is None or answer is None:
        own_checkout()
    if publish is None:
        from rule_format.published import ensure as publish
    unpublished = publish()
    if unpublished:
        raise CheckerFailed("a rulebook (a state law or a zoning district) isn't published, so the checker would answer without its rules: "
                            + "; ".join(unpublished))
    if answer is None:
        from design_checker.__main__ import answer
    got = answer(request)
    if not isinstance(got, dict) or got.get("ok") is not True or not isinstance(got.get("result"), dict):
        raise CheckerFailed(f"the checker gave no result for {name}: {json.dumps(got, ensure_ascii=False)[:2000]}")
    from design_checker.recorders import refusal
    short = refusal(got, f"the checker's answer to {name}")      # a law dropped: never written (GOD-185)
    if short:
        raise CheckerFailed(short)
    return json.dumps(got, indent=1, ensure_ascii=False)


def _named(request: Path) -> str:
    """A request as an error names it: its path in the repository (both buildings' files are revit_check_site_request.json)."""
    try:
        return request.resolve().relative_to(REPO).as_posix()
    except ValueError:
        return str(request)


def write(out: Path = OUT, request: Path = REQUEST, answer=None, publish=None, change=None) -> Path:
    """Writes the answer to `out` whole or not at all (a temporary file, then one replace), so a C# test never reads
    half a file and a failed run keeps the earlier one. `change`: what is changed in the request first (CHANGES); an
    error then names the building it made, "(changed: four_unit_use_conflict)", never only the request it changed
    (review round 2 of GOD-12 PR 5)."""
    sent = json.loads(request.read_text(encoding="utf-8"))
    named = _named(request)
    if change:
        named += f" (changed: {next((k for k, f in CHANGES.items() if f is change), getattr(change, '__name__', 'a change'))})"
    made = text(change(sent) if change else sent, answer, publish, named)
    out.parent.mkdir(parents=True, exist_ok=True)
    tmp = out.with_name(f".{out.name}.{os.getpid()}.tmp")         # hidden: a generated name (rulebook.generated_name)
    try:
        tmp.write_text(made, encoding="utf-8", newline="\n")
        os.replace(tmp, out)
    finally:
        tmp.unlink(missing_ok=True)
    return out


def main(argv: list[str] | None = None) -> int:
    """Answers each building named (four_unit when none is), in the order given; stops at the first that fails."""
    names = argv or ["four_unit"]
    unknown = [n for n in names if n not in BUILDINGS]
    if unknown:
        print(f"no building named {', '.join(unknown)}: name one of {', '.join(BUILDINGS)}", file=sys.stderr)
        return 2
    for name in names:
        request, out = BUILDINGS[name]
        try:
            change = CHANGES.get(name)
            path = write(out, request, change=change) if change else write(out, request)
        except CheckerFailed as e:
            print(e, file=sys.stderr)
            return 1
        print(f"wrote {path.relative_to(REPO).as_posix()}")
    return 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    sys.exit(main(sys.argv[1:]))
