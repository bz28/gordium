"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): the
ceiling on an occupant load not worked out (occupant_load._bounds, the egress UI audit's 6). The building, its fixtures
and its stated ground are in four_unit_case.py and conftest.py beside this file."""

import re
import sys
from pathlib import Path

import pytest

from design_checker import occupant_load, present
from rule_format.rulebook import REPO, load

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, build  # noqa: E402


# ---- the ceiling on an occupant load not worked out (occupant_load._bounds, 2026-11-26: the egress UI audit's 6) -------

THREE = "general.bc_1006_2_1_1_three_or_more_exits"
CEILING_FACTS = {"loads_not_by_area": False, "occupied_outdoor_areas": False}


def _no_functions(**building):
    desc = build.interior_of()
    for r in desc["rooms"]:
        r.pop("function", None)
    desc["building"] = {**desc["building"], **building}
    return desc


@pytest.mark.parametrize("sprinkler, mezzanines, ceiling", [
    ("none", False, 360),          # 1,800 sq ft / 5
    ("nfpa_13r", False, 360),      # the sprinkler system changes nothing here
    ("nfpa_13r", None, None),      # a mezzanine not ruled out (1004.2.2): no ceiling; the mezzanine fact is asked
])
def test_the_three_exit_rule_settles_on_the_floor_area_with_no_function_stated(routes, before, sprinkler, mezzanines,
                                                                              ceiling):
    """The audit's finding 6: with no room function stated, the four apartments' 1006.2.1.1 rows asked for each
    room's function, though no function can put 501 people on a 1,800 sq ft story. With the building's facts the
    ceiling needs stated (no area counted by seats, lanes or actual load, no outdoor areas the occupants use, no
    mezzanine), each apartment's row complies on the ceiling; the rows that change are only rules reading an
    occupant load, only from needs review, and never to a fail. Where one fact is missing it asks that fact (here
    mezzanines), before the rooms' functions."""
    building = {**CEILING_FACTS, "sprinkler_system": sprinkler, **({} if mezzanines is None else
                                                                   {"mezzanines": mezzanines})}
    now = _check(_no_functions(**building), routes)
    rows = [r for r in now["rows"] if r["rule"] == THREE and r["name"].startswith("Apartment")]
    assert len(rows) == 4
    if ceiling is None:
        assert {r["outcome"] for r in rows} == {present.REVIEW}
        assert all(r["bound_facts"] == ["mezzanines"] for r in rows)
        items = [i for i in now["items"] if i["rule"] == THREE and i["status"] == present.REVIEW]
        assert len(items) == 4 and all(i["causes"][0]["field"] == "building.mezzanines" for i in items), items
        return
    assert {r["outcome"] for r in rows} == {"pass"}
    assert all(f"can be at most {ceiling}" in r["reason"] for r in rows), rows[0]["reason"]
    with pytest.MonkeyPatch.context() as m:          # the same building and facts with no ceiling: what it moves
        m.setattr(occupant_load, "_bounds", lambda *a, **k: None)
        base = _check(_no_functions(**building), routes)
    rules = {r["id"]: r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building"
                                      / "5_building_code_rules/drafted/general.yaml")["rules"]}
    moved = {k: (base["results"][k], now["results"][k]) for k in now["results"]
             if now["results"][k] != base["results"].get(k)}
    assert THREE in moved
    for k, (was, is_) in moved.items():
        r = rules.get(k.split(":")[0])
        assert r is not None and re.search(r"(space|story)_occupant_load", str(
            [r.get(f) for f in ("check", "review_when", "applies_when")])), k
        assert was == present.REVIEW and is_ != "fail", (k, was, is_)
