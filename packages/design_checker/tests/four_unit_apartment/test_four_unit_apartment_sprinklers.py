"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): where a
sprinkler system is required (Chapter 9 part a, 903.2.8) and an NFPA 13R system's limits. The building, its fixtures and
its stated ground are in four_unit_case.py and conftest.py beside this file."""

import sys
from pathlib import Path

from design_checker import code_scope, present

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, build  # noqa: E402


# ---- Chapter 9 part a (2026-11-27): where a sprinkler system is required, 903.2.8 for Group R -----------------------

R_RULE = "general.bc_903_2_8_group_r_sprinklers"


def test_903_2_8_fails_the_apartment_as_stated_and_follows_each_sprinkler_system(got, routes):
    """The apartment, Group R-2 with no sprinkler system: 903.2.8 asks a system throughout every building with a
    Group R fire area, so it fails on each story, whatever its size. Stated NFPA 13 it passes; NFPA 13R needs review
    at its two stories (903.3.1.2's heights not stated: the 13R limits PR) and fails at five, where it is no
    903.3.1.2 system (its flag, naming the four stories, still shown: review round 4); NFPA 13D fails in an R-2 of
    dwelling units, not townhouses (903.3.1.3), and needs review while either isn't stated. 903.3.1.2's two flags show
    only with a 13R system, 903.3.1.3's only with a 13D one; nothing outside Chapter 9 is compared here."""
    rows = [r for r in got["rows"] if r["rule"] == R_RULE]
    assert len(rows) == 2 and {r["outcome"] for r in rows} == {"fail"} and got["results"][R_RULE] == "fail"
    cases = [({"sprinkler_system": "nfpa_13"}, "met_as_stated"),       # a pass on the stated system alone
             ({"sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 2}, "needs_review"),
             ({"sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 5}, "fail"),
             ({"sprinkler_system": "nfpa_13r"}, "needs_review"),
             ({"sprinkler_system": "nfpa_13d", "townhouse_units": False, "r2_sleeping_units": False}, "fail"),
             ({"sprinkler_system": "nfpa_13d", "r2_sleeping_units": False}, "needs_review")]
    for stated, want in cases:
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **stated}
        now = _check(interior, routes)["results"]
        assert now[R_RULE] == want, stated
        system = stated["sprinkler_system"]
        # review round 4: 903.3.1.2's flag shows wherever 13R is stated, above four stories too (where it isn't one)
        assert now["general.bc_903_3_1_2_nfpa_13r_limits"] == ("needs_review" if system == "nfpa_13r"
                                                                else "not_applicable"), stated
        assert now["general.bc_903_3_1_3_nfpa_13d_scope"] == ("needs_review" if system == "nfpa_13d"
                                                               else "not_applicable"), stated
        assert now["general.bc_903_2_5_1_group_h_sprinklers"] == "not_applicable"
        assert now["general.bc_903_2_6_group_i_sprinklers"] == "not_applicable"


def test_a_13r_system_above_four_stories_is_said_where_the_architect_reads(routes):
    """Review round 4: with NFPA 13R stated above four stories the sprinkler fact is no (it isn't a 903.3.1.2 system),
    so the lines the architect reads must say why: 903.3.1.2's flag still shows, naming the four stories, and 716.2.2.3's
    flag never says no sprinkler system is stated."""
    interior = build.interior_of()
    interior["building"] = {**interior["building"], "sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 5}
    got = _check(interior, routes)
    by_rule = {i["rule"]: i for i in got["items"] if i.get("rule")}
    assert got["results"]["general.bc_903_3_1_2_nfpa_13r_limits"] == present.REVIEW
    assert "more than four stories" in by_rule["general.bc_903_3_1_2_nfpa_13r_limits"]["reason"]
    assert "no sprinkler system stated" not in by_rule["general.bc_716_2_2_3_exit_enclosure_door_temperature_rise"]["reason"]


def test_a_13r_systems_limit_is_asked_by_its_own_fact_and_a_person_checks_where_no_fact_settles_it(routes):
    """The 13R limits PR's review: with an NFPA 13R system stated and two stories, the rows resting on it ask for its
    heights (Gordium: 13R heights within limits), saying the system is stated, never "not stated for the project" nor
    to set the sprinkler system again; in a building of Group R beside another group no fact can settle it, so the
    rows say a person checks."""
    def causes(**building):
        desc = build.interior_of()
        desc["building"] = {**desc["building"], **building}
        return [c for i in _check(desc, routes)["items"] for c in i.get("causes") or []
                if c.get("measure") == "sprinklered_903_3_1_2" or str(c.get("key")).endswith("sprinklered_903_3_1_2")]
    got = causes(sprinkler_system="nfpa_13r", stories_above_grade_plane=2)
    assert got and all(c["field"] == "building.nfpa_13r_heights_within" for c in got), got[:2]
    assert all(c["words"].startswith("sprinkler system (NFPA 13R): stated") and "not stated for the project"
               not in c["words"] for c in got), got[:2]
    assert all(c["words"].endswith("not stated yet: whether its heights are within 903.3.1.2's (Gordium: 13R "
                                   "heights within limits)") for c in got), got[0]["words"]   # round 3 of #288
    from design_checker import ui_data                  # review round 2 of #288: the ask the pane shows is it too
    for c in got:
        ask = ui_data._from_cause(c, "story")
        assert (ask["field"], ask["headline"]) == ("building.nfpa_13r_heights_within",
                                                   ui_data.FIELD_HEADLINES["building.nfpa_13r_heights_within"]), ask
    mixed = causes(sprinkler_system="nfpa_13r", stories_above_grade_plane=2, nfpa_13r_heights_within=True,
                   occupancy_groups=["R-2", "B"])
    assert mixed and all(c["key"] == "decide:sprinklered_903_3_1_2" and c["words"] == code_scope.NFPA_13R_BY_HAND
                         for c in mixed), mixed[:2]
    assert "903.2.6 exception 1 in a Group I-1 Condition 1 facility" in code_scope.NFPA_13R_BY_HAND   # round 3
