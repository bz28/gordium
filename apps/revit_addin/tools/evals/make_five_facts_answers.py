"""The two test apartments' answers with the five facts the Setup form now requires before a check (Ben's decision 1 of
2026-12-06: zoning district, use, occupancy group, stories above grade plane, sprinklers and new or existing), for the
flow metrics (apps/revit_addin/tools/flow_metrics): what the architect sees once the form has them, measured beside the
recorded requests (which state none of the building's facts, so every group's rules are in them).

Each is the checker's own answer to the building's Revit request (make_apartment_answer.py's) with the building block
the add-in sends (ProjectCheck.BuildingFacts' fields) holding the five facts as an architect would state them for that
model: R-2 (BCNYS 310.3: more than two dwelling units, permanent occupants), its stories above grade plane (the
four-unit's two levels of rooms, the twelve-unit's request's own three), no sprinkler system stated as "none" (the most
cautious: a sprinklered building's rules can only ask less), new work (existing_building_work false). The script refuses an
answer whose code isn't decided as the Building Code (a fact the checker didn't read). Only the answer is written, never by hand; made,
never committed (.gitignore). From the repository folder:

    python apps/revit_addin/tools/evals/make_five_facts_answers.py
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import make_apartment_answer as base  # noqa: E402

# the keys the add-in sends (ProjectCheck.BuildingFacts: new or existing is existing_building_work, false for new)
FACTS = {
    "four_unit": {"occupancy_groups": ["R-2"], "stories_above_grade_plane": 2, "sprinkler_system": "none", "existing_building_work": False},
    "twelve_unit": {"occupancy_groups": ["R-2"], "stories_above_grade_plane": 3, "sprinkler_system": "none", "existing_building_work": False},
}


def main() -> int:
    for name, facts in FACTS.items():
        request, out = base.BUILDINGS[name]
        req = json.loads(request.read_text(encoding="utf-8"))
        building = dict((req.get("interior") or {}).get("building") or {})
        building.update(facts)
        req.setdefault("interior", {})["building"] = building
        target = out.with_name(out.name.replace("_check_answer.json", "_five_facts_check_answer.json"))
        try:
            made = base.text(req, name=base._named(request))
        except base.CheckerFailed as e:
            print(e, file=sys.stderr)
            return 1
        # the facts read as the checker reads them: the code decided (the Building Code, a multiple-family dwelling),
        # never undecided because a fact wasn't read (review round 1: a key the checker doesn't read left it undecided)
        decided = (json.loads(made)["result"].get("which_code") or {}).get("code")
        if decided != "building_code":
            print(f"{name}: the code wasn't decided as the Building Code ({decided!r}): a fact wasn't read", file=sys.stderr)
            return 1
        target.write_text(made, encoding="utf-8", newline="\n")
        print(f"wrote {target.relative_to(base.REPO).as_posix()}")
    return 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    sys.exit(main())
