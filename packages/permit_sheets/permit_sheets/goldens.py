"""The golden permit sheets: every test house's sheets, built fresh and compared with the committed ones.

    python -m permit_sheets --check     # every golden matches a fresh build (a test runs this too)
    python -m permit_sheets --write     # record them again, only when an answer should change

Each house is checked with the same plain test lot (a 60 x 110 ft lot in Ithaca's R-1b, one box of a house: zoning
isn't what these sheets are about) through source.checked, the command's own fingerprint-guarded way in. The
fingerprints of the rules and of Gordium's code, and each law's rulebook sha256, change with any change to either,
so the goldens record the ones they were made with (manifest.json) and a fresh build prints those, once the guard
has passed with today's: every other word, number and line must be the same. (A rule added to the house code that
changes no house's result so changes no golden; that the sheets print the rulebook's own sha256 is
test_permit_sheets.py's to pin.)
"""

import hashlib
import json
import sys
from pathlib import Path

import yaml
from openpyxl import load_workbook

from design_checker.check import check_description, check_site
from rule_export.workbook import contents
from rule_format.place import only_place
from rule_format.rulebook import REPO

from .build import files, workbook
from .source import checked

GOLDENS = REPO / "test_data/goldens/permit_sheets"
# the test lot's place comes from the registry (only Ithaca has settings today), never named in shared code
FACTS = {"jurisdiction": only_place("the permit-sheet goldens", "name the test lot's place first").jurisdiction,
         "street_line": [[[0, 0], [60, 0]]],
         "corner_lot": False, "lot_surveyed": True, "ground_is_flat": True, "grade_elevation": 0,
         "use": "one_family_detached", "stories": 2, "zone": "R-1b"}
DATE = "2026-11-15"
HOUSES = {     # golden folder: (interior description, or None for no rooms drawn yet; title block project)
    "0_no_rooms_yet": (None, "Made-up house: massing only, no rooms drawn yet"),
    "1_ranch_compliant": ("test_data/interior_houses/1_ranch_compliant/house.yaml", "Made-up house 1: ranch"),
    "2_two_story_small_window": ("test_data/interior_houses/2_two_story_small_window/house.yaml",
                                 "Made-up house 2: two-story, small window"),
    "3_tall_riser": ("test_data/interior_houses/3_tall_riser/house.yaml", "Made-up house 3: tall riser"),
    "4_loft": ("test_data/interior_houses/4_loft/house.yaml", "Made-up house 4: sleeping loft"),
    "5_basement_window_well": ("test_data/interior_houses/5_basement_window_well/house.yaml",
                               "Made-up house 5: basement window well"),
    "orangetown_ny_80_south_william": ("test_data/real_houses/orangetown_ny_80_south_william/house.yaml",
                                       "Bennington model (transcribed from public drawings)"),
}
# each house's own story count (Ithaca's Stories, as the architect types it): the test lot's FACTS give 2, the
# massing box's; a one-story house says 1, so its "no stairs" is taken (model_measurement.interior's
# _stairs_against_floors refuses it beside two or more stories) and the ranch is a compliant one-story example
STORIES = {"1_ranch_compliant": 1}
ADDRESS = {"orangetown_ny_80_south_william": "80 South William Street, Lot 2, Pearl River (Town of Orangetown), NY; "
                                             "checked as if in Ithaca's R-1b on a test lot"}


# Building Code buildings (building.py's sheets): each checked from the add-in's own description of it, as the worker
# checks a Revit request (check_description), never on the test lot
BUILDINGS = {
    "four_unit_apartment": ("Four-unit apartment (Gordium's Building Code test building)",
                            "Made-up building on a test lot"),
    "europa_round_6": ("Europa restaurant (Revit model as read at the walkthrough's round 6)",
                       "365 Connecticut (the zone is a stand-in: Ithaca's B-2a)"),
}
# the test buildings' folder is the test lot's place's (the registry's), never named in shared code
FOUR_UNIT = (REPO / "test_data/test_sites" / Path(FACTS["jurisdiction"]).relative_to("regulations/jurisdictions")
             / "four_unit_apartment")
EUROPA = REPO / "test_data/permit_models/365_connecticut/revit_request_round_6.json"


def building_inputs(name: str) -> tuple[dict, dict, dict]:
    """(site, lot facts, interior description) of a Building Code golden.
    - four_unit_apartment: the add-in's request for Gordium's four-unit building (its site and lot facts), the
      interior as its eval marks it (make_ny_build_data.interior_of, as the eval's tests check it), on the eval's
      stated ground (flat at 0 ft), so its routes are traced: exits, travel distance, common path, loads;
    - europa_round_6: the Revit add-in's request for the Europa restaurant after the walkthrough's six rounds of marks
      (test_data/permit_models/365_connecticut/revit_request_round_6.json), as sent."""
    if name == "four_unit_apartment":
        req = json.loads((FOUR_UNIT / "revit_check_site_request.json").read_text(encoding="utf-8"))
        tools = str(REPO / "apps/revit_addin/tools/evals")
        if tools not in sys.path:
            sys.path.insert(0, tools)
        import make_ny_build_data
        return req["site"], {**req["facts"], "ground_is_flat": True, "grade_elevation": 0},             make_ny_build_data.interior_of()
    req = json.loads(EUROPA.read_text(encoding="utf-8"))
    return req["site"], req["facts"], req["interior"]


def _box(x0, y0, x1, y1, z0, z1):
    ring = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]
    walls = [{"points": [[*ring[i], z0], [*ring[(i + 1) % 4], z0], [*ring[(i + 1) % 4], z1], [*ring[i], z1]]}
             for i in range(4)]
    return {"id": "house", "faces": [{"points": [[x, y, z0] for x, y in ring]},
                                     {"points": [[x, y, z1] for x, y in ring]}, *walls], "problems": []}


def site() -> dict:
    """The test lot and its house box, in feet (the measuring's site form)."""
    pts = [(0, 0), (60, 0), (60, 110), (0, 110)]
    return {"units": "ft", "lot": {"id": "lot", "edges": [{"points": [list(pts[i]), list(pts[(i + 1) % 4])],
                                                           "curved": False} for i in range(4)]},
            "buildings": [_box(10, 25, 40, 75, 0, 30)], "problems": []}


def facts_of(name: str) -> dict:
    """The test lot's facts for one house: FACTS, with the house's own story count (STORIES) where it has one."""
    return {**FACTS, **({"stories": STORIES[name]} if name in STORIES else {})}


def interior_of(name: str):
    """The house's interior description, stated a new building (Project details' Project work: New building): every golden
    house is a made-up or transcribed new house, so the guard for work on an existing house (Appendix BO,
    design_checker/existing_work.py) stays out of its sheets."""
    path = HOUSES[name][0]
    if path is None:
        return None
    house = yaml.safe_load((REPO / path).read_text(encoding="utf-8"))
    house["building"] = {"existing_building_work": False, **(house.get("building") or {})}   # a statement it makes stands
    return house


def project_of(name: str) -> dict:
    if name in BUILDINGS:
        return {"title": BUILDINGS[name][0], "address": BUILDINGS[name][1], "date": DATE}
    return {"title": HOUSES[name][1], "address": ADDRESS.get(name, "Made-up house on a test lot"), "date": DATE}


def gathered(name: str, recorded: dict | None = None) -> dict:
    """The house checked (through the guarded way in) and gathered; with `recorded`, the fingerprints printed are
    the recorded ones (the guard has already passed with today's)."""
    if name in BUILDINGS:
        where, facts, house = building_inputs(name)
        got = checked(lambda: check_description(where, facts, today=DATE, interior=house), house)
    else:
        house = interior_of(name)
        got = checked(lambda: check_site(site(), facts_of(name), name=name, today=DATE, interior=house), house)
    if recorded:
        got["worker_fingerprint"] = recorded["worker_fingerprint"]
        for law in got["laws"]:
            law["fingerprints"] = {k: recorded["rules_fingerprints"].get(k, v) for k, v in law["fingerprints"].items()}
            law["rulebook_sha256"] = (recorded.get("rulebook_sha256") or {}).get(law["key"], law["rulebook_sha256"])
    return got


def build(name: str, recorded: dict | None = None) -> tuple[dict, object, dict]:
    """(files, workbook, manifest) for one house."""
    got = gathered(name, recorded)
    out = files(got, project_of(name))
    manifest = {"worker_fingerprint": got["worker_fingerprint"],
                "rules_fingerprints": {k: v for law in got["laws"] for k, v in law["fingerprints"].items()},
                "rulebook_sha256": {law["key"]: law["rulebook_sha256"] for law in got["laws"]},
                "files": {n: hashlib.sha256(b).hexdigest() for n, b in sorted(out.items())}}
    return out, workbook(got, project_of(name)), manifest


KEPT = ("permit_sheets.pdf", "code_analysis.csv", "escape_window_schedule.csv")   # committed; SVGs are the same marks
# a building's code_analysis.csv runs to megabytes (every rule's whole reason, on Europa 5 MB): its sha256 in the
# manifest pins it, and the workbook by its contents' sha256, so only the sheets themselves are committed
KEPT_BUILDING = ("permit_sheets.pdf",)


def _kept(name: str) -> tuple:
    return KEPT_BUILDING if name in BUILDINGS else KEPT


def _workbook_sha(wb) -> str:
    return hashlib.sha256(json.dumps(contents(wb), sort_keys=True, default=str).encode("utf-8")).hexdigest()


def write(name: str) -> None:
    folder = GOLDENS / name
    folder.mkdir(parents=True, exist_ok=True)
    out, wb, manifest = build(name)
    for n in _kept(name):
        (folder / n).write_bytes(out[n])
    for n, b in out.items():
        if n.endswith(".svg") and n.split(".")[0] in ("G-001", "LS-101", "A-601") + (("LS-102",) if name in BUILDINGS
                                                                                     else ()):
            (folder / n).write_bytes(b)          # one sample page of each sheet, to open in a browser
    if name in BUILDINGS:
        manifest["workbook_contents_sha256"] = _workbook_sha(wb)
    else:
        wb.save(folder / "permit_sheets.xlsx")
    (folder / "manifest.json").write_text(json.dumps(manifest, indent=1, sort_keys=True) + "\n", encoding="utf-8")


def differences(name: str) -> list[str]:
    """What differs between the committed golden and a fresh build (empty: the same)."""
    folder = GOLDENS / name
    if not (folder / "manifest.json").is_file():
        return [f"{name}: missing (python -m permit_sheets --write)"]
    recorded = json.loads((folder / "manifest.json").read_text(encoding="utf-8"))
    out, wb, manifest = build(name, recorded)
    diffs = [f"{name}/{n}" for n in sorted(set(manifest["files"]) | set(recorded["files"]))
             if manifest["files"].get(n) != recorded["files"].get(n)]
    for n in _kept(name) + tuple(p.name for p in sorted(folder.glob("*.svg"))):
        if not (folder / n).is_file() or (folder / n).read_bytes() != out.get(n):
            diffs.append(f"{name}/{n}")
    if name in BUILDINGS:
        if recorded.get("workbook_contents_sha256") != _workbook_sha(wb):
            diffs.append(f"{name}/permit_sheets.xlsx")
    elif contents(load_workbook(folder / "permit_sheets.xlsx")) != contents(wb):
        diffs.append(f"{name}/permit_sheets.xlsx")
    return sorted(set(diffs))


def names() -> list[str]:
    """The test houses (a house's set; other packages' tests check each one's grouping)."""
    return list(HOUSES)


def all_names() -> list[str]:
    """Every golden: the houses, then the Building Code buildings."""
    return list(HOUSES) + list(BUILDINGS)

