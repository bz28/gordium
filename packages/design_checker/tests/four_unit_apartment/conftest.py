"""The four-unit apartment eval's shared fixtures (four_unit_case.py holds the building and its check). Each is worked
out once per test session (per worker), as it was once per module when the eval was one file: the routes are measured
once (a room's function changes no geometry), and every check reuses them."""

import sys
from pathlib import Path

import pytest

from design_checker import egress
from rule_format.rulebook import load

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import FLAT, FOLDER, NO_MALL, _check, build  # noqa: E402


@pytest.fixture(scope="session")
def laws():
    return egress.laws("regulations/jurisdictions/new_york/ithaca_city")


@pytest.fixture(scope="session")
def routes():
    """The building's routes, measured once (a room's function changes no geometry), on the eval's stated ground (flat
    at 0, as the architect's Setup gives it), each stair's door out marked as the architect marks it by accepting
    Gordium's reading (GOD-98: never traced unmarked)."""
    return egress.measure_routes(build.interior_of(), ground=FLAT)


@pytest.fixture(scope="session")
def got(routes):
    return _check(build.interior_of(), routes)


@pytest.fixture(scope="session")
def no_mall(routes):
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), **NO_MALL}
    return _check(desc, routes)


@pytest.fixture(scope="session")
def before(routes):
    """The same building with no room function stated: as it was before section group 3."""
    desc = build.interior_of()
    for r in desc["rooms"]:
        r.pop("function", None)
    return _check(desc, routes)


@pytest.fixture(scope="session")
def expected():
    return load(FOLDER / "expected.yaml")
