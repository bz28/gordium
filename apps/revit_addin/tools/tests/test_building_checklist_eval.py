"""The building checklist's eval tool (tools/evals/building_checklist_eval.py, plan A1): it states exactly what the
Revit card's "None of the others" states, and nothing the request already answers. Its lists are held to the C# card's
by BuildingChecklistTests.The_eval_tool_states_what_the_card_states; the twelve-unit run itself (minutes) is the PR's
eval, run by hand: `python apps/revit_addin/tools/evals/building_checklist_eval.py`."""

from __future__ import annotations

import sys
from pathlib import Path

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS / "evals"))

import building_checklist_eval as tool  # noqa: E402
from design_checker import code_scope  # noqa: E402


def test_each_fact_is_a_building_fact_the_checker_reads():
    assert len(tool.BUILDING) == len(set(tool.BUILDING))
    for key in tool.BUILDING:
        assert code_scope.FACTS.get(key) in ("yes_no", "smokeproof"), key     # smokeproof: All, None or "some"


def test_the_statement_covers_only_what_the_request_leaves_blank():
    request = {"interior": {"building": {"elevators": True, "smoke_barriers": False},
                            "has_none": [{"kind": "ramp", "source": "the architect's own"}]}}
    got = tool.stated(request)
    building = got["interior"]["building"]
    assert building["elevators"] is True                       # answered Yes: kept, never stated none
    assert building["smoke_barriers"] is False
    assert all(building[k] is False for k in tool.BUILDING if k not in ("elevators",))
    claims = got["interior"]["has_none"]
    assert [c["kind"] for c in claims] == ["ramp", "basement", "alternating_tread_device", "ships_ladder"]  # kept as it was
    assert claims[0]["source"] == "the architect's own"
    assert claims[1]["source"].startswith("ticked by the architect (Gordium: This house has no basements: Yes")
    assert claims[3]["source"].startswith("ticked by the architect (Gordium: This house has no ship ladders: Yes")
    assert request["interior"]["building"] == {"elevators": True, "smoke_barriers": False}   # the request isn't changed


def test_a_blank_request_gets_every_fact_and_every_claim():
    got = tool.stated({"interior": {}})
    assert got["interior"]["building"] == {k: False for k in tool.BUILDING}
    assert sorted(c["kind"] for c in got["interior"]["has_none"]) == sorted(tool.HAS_NONE)
    assert sorted(tool.HAS_NONE) == ["alternating_tread_device", "basement", "ramp", "ships_ladder"]
