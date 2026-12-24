"""An apartment building is never called a house (Linear GOD-164): every word the check gives the four-unit apartment
(the Building Code governs) says "building", and a Revit tick is named only as Revit shows it, in double quotes
("Gordium: This house has no ramps"), so the architect can find it in Properties. Words only: the verdicts are the
ones the eval's other tests pin."""

import re
import sys
from pathlib import Path

import pytest

from model_measurement.building_words import outside_quotes

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, build  # noqa: E402

HOUSE = re.compile(r"\bhouse\b", re.IGNORECASE)   # "lodging houses" is the law's own term
TICKS = [{"kind": k, "source": f"ticked by the architect (Gordium: This house has no {w}: Yes, on Project Information)"}
         for k, w in (("ramp", "ramps"), ("basement", "basements"), ("alternating_tread_device", "alternating tread devices"),
                      ("ships_ladder", "ship ladders"))]


def _strings(v, path=""):
    if isinstance(v, str):
        yield path, v
    elif isinstance(v, dict):
        for k, x in v.items():
            yield from _strings(x, f"{path}.{k}")
    elif isinstance(v, list):
        for i, x in enumerate(v):
            yield from _strings(x, f"{path}[{i}]")


@pytest.fixture(scope="module")
def ticked(routes):
    """The apartment with the four "has none" ticks the twelve-unit eval ticked (2026-12-24), the basements' given
    twice, so the measuring refuses it and the pane says why beside the tick ("stated, but not used")."""
    desc = build.interior_of()
    desc["has_none"] = list(desc.get("has_none") or []) + TICKS + [TICKS[1]]
    return _check(desc, routes)


def test_a_claim_not_used_is_said_of_the_building(ticked):
    why = ticked["has_none_not_used"]["basement"]
    assert "the building has no basements" in why and "house" not in why, why


def test_no_word_of_the_apartment_s_check_calls_it_a_house(got, ticked):
    for result in (got, ticked):
        said = [(p, w) for p, w in _strings(result) if HOUSE.search(outside_quotes(w))]
        assert not said, said[:20]


def test_a_tick_is_named_as_revit_shows_it_in_quotes(ticked):
    words = "\n".join(w for _, w in _strings(ticked))
    assert '"Gordium: This house has no ' in words                        # named, as Revit shows it
    assert not re.search(r'(?<!")Gordium: This house has no [a-z ]+(?!")', words.replace('"Gordium: This house', ""))


def test_no_building_code_rule_s_words_shown_call_the_building_a_house():
    """The Building Code's rules: every title and review reason (what a row shows) names a tick only in quotes. Notes,
    never shown, may name it bare. (GOD-164: 1023.2's second review reason named two ticks bare.)"""
    import yaml
    from rule_format.rulebook import REPO
    folder = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general"
    said = []
    for path in sorted(folder.glob("*.yaml")):
        for rule in (yaml.safe_load(path.read_text(encoding="utf-8")) or {}).get("rules") or []:
            for words in [rule.get("title") or "", *[r.get("reason") or "" for r in rule.get("review_when") or []]]:
                if HOUSE.search(outside_quotes(words)):
                    said.append((rule["id"], words[:120]))
    assert not said, said
