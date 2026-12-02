"""The Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): Gordium's two-story,
four-unit building, as the Revit reader reads it once built from revit_build_data.json and marked by eval_marks.yaml
(make_ny_build_data.interior_of), checked against its hand-worked expected.yaml: the Building Code governs, its rules
run on the routes' stories and spaces, each apartment's occupant load is worked out from its stated function (Table
1004.5, two readings: section group 3) so 1006.2.1.1 passes, and with no function stated it needs review, its group's
table rows give real verdicts (2026-11-23), and every flag is its own needs-review line. Never a pass the hand-work
doesn't give.

This module holds what the eval's test files share: the building (`build`), its stated facts and ground, and the
check that reuses the routes measured once (conftest.py's fixtures). Each topic's tests are in a
test_four_unit_apartment_<topic>.py beside it (split from one file on 2026-12-01: nearly every PR appended to its end,
so it was a constant merge conflict). A new test goes in its topic's file, or a new topic file."""

import copy
import sys

import pytest

from design_checker import egress
from rule_format.rulebook import REPO, Context

sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
import make_ny_build_data as build  # noqa: E402,F401

FOLDER = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment"
VALUES = {"use": "multiple_family", "dwelling_units": 4}
ALLOWED = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/ithaca_city").allowed()


def _check(desc, routes):
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
        return egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)


# Chapter 4 part a (2026-11-26): where the building may hold a covered or open mall (no space with its own exits or
# travel limit ruled out), 402.8 governs over Chapter 10, so no story's exits, corridor's width, capacity or rating
# passes on the load its rooms give: the stated-facts tests below state no mall too, and compare with the apartment
# as sent but for that (`no_mall`)
NO_MALL = {"special_egress_spaces": False}


FLAT = {"flat": 0.0}      # the eval's ground, flat at Level 1's floor (apartment.yaml: "flat ground at 0")


def _work(routes, **facts):
    desc = build.interior_of()
    building = {k: v for k, v in (desc.get("building") or {}).items() if k != "existing_building_work"}
    desc["building"] = {**building, **facts}
    return _check(desc, routes)
