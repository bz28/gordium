"""Sample workbooks of the Excel export, each from a fresh check of a test site (CI keeps them as a build artifact).

    python -m excel_export samples <folder>

- four_unit_apartment.xlsx: the Building Code eval's four-unit apartment (R-3a), checked from the very request the
  Revit add-in sends for it (test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json).
- scenario_02_rear_yard_six_inches_short.xlsx and scenario_14_b1b_two_story_office_under_the_minimum_height.xlsx:
  two of the hand-worked zoning scenarios the goldens run (an R-1b house whose rear yard is 6 in. short, and a B-1b
  office under the 25 ft minimum height), each with one measured non-conforming condition."""

from __future__ import annotations

import json
import sys
from pathlib import Path

from rule_format.place import plugin_place
from rule_format.rulebook import utf8_console

PLACE = plugin_place()
FOUR_UNIT = PLACE.test_sites / "four_unit_apartment/revit_check_site_request.json"
SCENARIOS = ["02_rear_yard_six_inches_short", "14_b1b_two_story_office_under_the_minimum_height"]


def samples(folder: Path) -> list[Path]:
    from design_checker import scenarios
    from design_checker.check import check_description, check_site
    folder.mkdir(parents=True, exist_ok=True)
    written = []
    request = json.loads(FOUR_UNIT.read_text(encoding="utf-8"))
    out = folder / "four_unit_apartment.xlsx"
    got = check_description(request["site"], request["facts"], out, request.get("extras"), today=request.get("today"),
                            interior=request.get("interior"))
    if got["report_error"]:
        raise SystemExit(f"{out}: {got['report_error']}")
    written.append(out)
    for name in SCENARIOS:
        site, facts, extras = scenarios.site(scenarios.load(scenarios.FOLDER / f"{name}.yaml"))
        out = folder / f"scenario_{name}.xlsx"
        got = check_site(site, facts, report_path=out, extras=extras)
        if got["report_error"]:
            raise SystemExit(f"{out}: {got['report_error']}")
        written.append(out)
    return written


def main(argv: list[str]) -> int:
    if len(argv) != 2 or argv[0] != "samples":
        print(__doc__)
        return 2
    for path in samples(Path(argv[1])):
        print(f"✓ {path}")
    return 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    utf8_console()
    sys.exit(main(sys.argv[1:]))
