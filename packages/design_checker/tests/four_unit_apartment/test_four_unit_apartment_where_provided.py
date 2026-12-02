"""The four-unit apartment's where-provided features (docs/decisions/2026-12-01_where_provided_features.md): the 17
building facts and the "no ramps" tick answered No set aside exactly the rows whose rules read them, each from needs
review to not applicable, never a pass; answered Yes nothing moves; left blank, each is asked on the Setup form. The
building, its fixtures and its stated ground are in four_unit_case.py and conftest.py beside this file."""

import re
import sys
from pathlib import Path

import pytest

from design_checker import code_scope

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, build  # noqa: E402

REQUIRING = ("smokeproof_enclosures", "underground_building", "high_rise_building", "aircraft_related_occupancy")
TICK = {"kind": "ramp", "source": "Gordium: This house has no ramps (Yes on Project Information)"}


def _desc(features=None, requiring=False, tick=False):
    """The apartment with the 17 facts answered `features` (None: blank), the facts 909.20 reads beside its feature
    answered No where `requiring` (no smokeproof enclosure, and none can be required: not underground, not a
    high-rise, not aircraft-related), and the "no ramps" tick."""
    desc = build.interior_of()
    desc["building"] = dict(desc.get("building") or {})
    if features is not None:
        desc["building"].update({f: features for f in code_scope.WHERE_PROVIDED})
    if requiring:
        desc["building"].update({k: False for k in REQUIRING})
    if tick:
        desc["has_none"] = list(desc.get("has_none") or []) + [TICK]
    return desc


@pytest.fixture(scope="module")
def before(routes):
    """The apartment with the facts beside the features answered, the features blank: what a No is compared with."""
    return _check(_desc(requiring=True), routes)


@pytest.fixture(scope="module")
def answered_no(routes):
    return _check(_desc(False, requiring=True, tick=True), routes)


def _reads_a_feature(laws) -> set:
    names = set(code_scope.WHERE_PROVIDED) | {code_scope.RAMPS}
    return {r["id"] for law in laws["laws"] for r in law["rules"] if isinstance(r, dict)
            and isinstance(r.get("applies_when"), str) and set(re.findall(r"[a-z_0-9]+", r["applies_when"])) & names}


def test_a_no_to_each_feature_moves_only_its_rows_and_only_to_not_applicable(before, laws, answered_no):
    moved = {k: (before["results"][k], answered_no["results"][k]) for k in before["results"]
             if before["results"][k] != answered_no["results"][k]}
    assert set(moved.values()) == {("needs_review", "not_applicable")}           # never a pass, a fail or met
    expected = {k for k in _reads_a_feature(laws) if before["results"].get(k) == "needs_review"}
    assert set(moved) == expected and len(moved) >= 190
    # every row it set aside says it rests on the architect's statement
    for item in answered_no["items"]:
        if item.get("rule") in moved:
            assert "This rests on your statement, not on the model" in item["reason"], item["id"]


def test_a_yes_to_each_feature_moves_nothing(got, routes):
    yes = _check(_desc(True), routes)
    assert yes["results"] == got["results"]


def test_left_blank_each_feature_is_asked_and_answered_none_is(before, answered_no):
    assert set(code_scope.WHERE_PROVIDED) <= set(before["setup_facts"])
    assert not set(code_scope.WHERE_PROVIDED) & set(answered_no["setup_facts"])
