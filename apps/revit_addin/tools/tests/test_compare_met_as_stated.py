"""The eval comparison reads "met as stated" (docs/decisions/2026-11-30_met_as_stated.md): a word it knows, and a
false pass wherever the hand-worked truth is neither met as stated nor complies (met is less kind than complies, so
met where the truth complies is cautious, never a false pass)."""

from __future__ import annotations

import sys
from pathlib import Path

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS / "evals"))

import compare_check_result as tool  # noqa: E402


def test_met_as_stated_is_a_word_the_tool_reads():
    assert tool.word("met_as_stated") == "met_as_stated"


def test_met_as_stated_beside_any_other_truth_is_a_false_pass():
    assert not tool.false_pass("met_as_stated", "met_as_stated")
    assert not tool.false_pass("met_as_stated", "complies")          # the truth complies: met is the cautious word
    for truth in ("needs_review", "does_not_comply", "not_checked", "not_applicable"):
        assert tool.false_pass("met_as_stated", truth), truth
    # and nothing kinder than it is hidden: a pass where the truth is met as stated is a false pass too
    assert tool.false_pass("complies", "met_as_stated")
    assert not tool.false_pass("needs_review", "met_as_stated")
