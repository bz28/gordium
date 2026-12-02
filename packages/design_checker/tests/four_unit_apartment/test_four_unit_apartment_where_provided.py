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

TICK = {"kind": "ramp", "source": "Gordium: This house has no ramps (Yes on Project Information)"}


def _answered(routes, value: bool):
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), **{f: value for f in code_scope.WHERE_PROVIDED}}
    if not value:
        desc["has_none"] = list(desc.get("has_none") or []) + [TICK]
    return _check(desc, routes)


@pytest.fixture(scope="module")
def answered_no(routes):
    return _answered(routes, False)


def _reads_a_feature(laws) -> set:
    names = set(code_scope.WHERE_PROVIDED) | {code_scope.RAMPS}
    return {r["id"] for law in laws for r in law["rules"] if isinstance(r, dict)
            and isinstance(r.get("applies_when"), str) and set(re.findall(r"[a-z_0-9]+", r["applies_when"])) & names}


def test_a_no_to_each_feature_moves_only_its_rows_and_only_to_not_applicable(got, laws, answered_no):
    moved = {k: (got["results"][k], answered_no["results"][k]) for k in got["results"]
             if got["results"][k] != answered_no["results"][k]}
    assert set(moved.values()) == {("needs_review", "not_applicable")}           # never a pass, a fail or met
    expected = {k for k in _reads_a_feature(laws) if got["results"].get(k) == "needs_review"}
    assert set(moved) == expected and len(moved) >= 190
    # every row it set aside says it rests on the architect's statement
    for item in answered_no["items"]:
        if item.get("rule") in moved:
            assert "This rests on your statement, not on the model" in item["reason"], item["id"]


def test_a_yes_to_each_feature_moves_nothing(got, routes):
    yes = _answered(routes, True)
    assert yes["results"] == got["results"]


def test_left_blank_each_feature_is_asked_and_answered_none_is(got, answered_no):
    assert set(code_scope.WHERE_PROVIDED) <= set(got["setup_facts"])
    assert not set(code_scope.WHERE_PROVIDED) & set(answered_no["setup_facts"])
