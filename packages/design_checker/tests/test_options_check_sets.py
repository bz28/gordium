"""The options answer's topics (check sets), asked with "check_sets": true (the architect-experience redesign of
2026-12-06: the topics card shows while the first check runs, before any answer carries them): exactly the catalog a
check's answer carries (view.check_sets), and nothing new without the flag (the older commands' answers stay as they
were)."""
from design_checker.__main__ import answer
from rule_format import check_sets

ITHACA = "regulations/jurisdictions/new_york/ithaca_city"


def test_the_topics_are_the_checks_own_catalog_only_when_asked():
    asked = answer({"id": 1, "cmd": "options", "jurisdiction": ITHACA, "check_sets": True})
    assert asked["ok"] is True
    assert asked["result"]["check_sets"] == check_sets.catalog(check_sets.mapping())
    sets = asked["result"]["check_sets"]
    assert {"sets", "presets"} <= set(sets) and sets["sets"] and sets["presets"]
    plain = answer({"id": 2, "cmd": "options", "jurisdiction": ITHACA})
    assert "check_sets" not in plain["result"]
    assert {k: v for k, v in asked["result"].items() if k != "check_sets"} == plain["result"]
