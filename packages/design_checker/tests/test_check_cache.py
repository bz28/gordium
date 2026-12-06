"""The checker gives exactly the same answer on a first check (every rule file parsed) and on the next ones
(every rule file from the cache, rule_format.rulebook._kept), in every district that has a rulebook, and the next
checks are faster. That the cache reads each file exactly as the code did before it is pinned file by file in
rule_format/tests/test_kept.py (against yaml.load and the old loops, no cache involved)."""
import json
import sys
import time

import pytest
import yaml

from design_checker.check import check_site
from rule_format import formula, rulebook
from rule_format.rulebook import REPO, jurisdictions, rulebook_paths

sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
from test_measure import FACTS, box, lot  # noqa: E402

PLAIN = lot([(0, 0), (50, 0), (50, 100), (0, 100)])
HOUSES = [box(10, 25, 40, 75, 0, 30),          # inside every yard
          box(3, 20, 47, 95, 0, 38),           # too close to every line, too tall
          box(8, 22, 41, 78, 0, 36.5)]         # near the limits: rows that turn on the survey


def districts():
    return [(j.relative_to(REPO).as_posix(), p.stem) for j in jurisdictions()
            for p in rulebook_paths(j / "5_zoning_rules") if p.parent == j / "5_zoning_rules"]


def answer(result) -> str:
    return json.dumps(result, sort_keys=True, default=repr)


@pytest.mark.parametrize("city,zone", districts())
def test_every_district_checks_the_same_on_a_first_check_and_from_the_cache(city, zone, monkeypatch):
    parsed = []
    real = yaml.load
    monkeypatch.setattr(yaml, "load", lambda text, Loader: (parsed.append(1), real(text, Loader=Loader))[1])
    for surveyed in (True, False):
        facts = {**FACTS, "jurisdiction": city, "zone": zone, "lot_surveyed": surveyed}
        for house in HOUSES:
            site = {"units": "ft", "lot": PLAIN, "buildings": [house], "problems": []}
            rulebook._KEPT.clear()
            formula._names.cache_clear()
            monkeypatch.setenv(rulebook.PARSE_ONLY, "1")   # nothing kept on disk either (rulebook._parsed_on_disk)
            before = len(parsed)
            cold = answer(check_site(site, facts))          # every file parsed fresh, every formula walked
            assert len(parsed) > before                     # ... really parsed
            monkeypatch.delenv(rulebook.PARSE_ONLY)
            warm = answer(check_site(site, facts))          # every file from the cache
            assert warm == cold, (zone, surveyed, house["id"] if isinstance(house, dict) else house)


@pytest.mark.parametrize("city,zone", districts())
def test_every_district_checks_the_same_with_and_without_the_formula_names_cache(city, zone, monkeypatch):
    """formula.names kept per formula text (formula._names) changes no answer: every check is the same as with
    each formula walked afresh on every call."""
    facts = {**FACTS, "jurisdiction": city, "zone": zone, "lot_surveyed": False}
    sites = [{"units": "ft", "lot": PLAIN, "buildings": [house], "problems": []} for house in HOUSES]
    kept = [answer(check_site(site, facts)) for site in sites]
    monkeypatch.setattr(formula, "_names", formula._names.__wrapped__)
    assert [answer(check_site(site, facts)) for site in sites] == kept


def test_there_is_a_district_to_check():
    assert districts()


def test_a_rule_edited_in_one_check_never_reaches_the_next():
    """A caller that edits the rules it was given (here: every check turned to True) can't make the next check
    pass: the cache hands out copies."""
    city, zone = districts()[0]
    facts = {**FACTS, "jurisdiction": city, "zone": zone}
    site = {"units": "ft", "lot": PLAIN, "buildings": [HOUSES[1]], "problems": []}
    before = answer(check_site(site, facts))
    for rule in rulebook.load(rulebook.rulebook_for(REPO / city, zone))["rules"]:
        rule["check"] = "True"
    assert answer(check_site(site, facts)) == before
    assert "FAIL" in before


def test_a_second_check_is_faster_than_a_cold_one(monkeypatch):
    city, zone = districts()[0]
    facts = {**FACTS, "jurisdiction": city, "zone": zone}
    site = {"units": "ft", "lot": PLAIN, "buildings": [HOUSES[0]], "problems": []}
    check_site(site, facts)                     # imports and the formula cache warmed for both timings
    cold = []
    monkeypatch.setenv(rulebook.PARSE_ONLY, "1")    # cold: nothing kept anywhere, so every file is parsed (no
    for _ in range(3):                              # reading kept on disk either: rulebook._parsed_on_disk)
        rulebook._KEPT.clear()
        t = time.perf_counter()
        check_site(site, facts)
        cold.append(time.perf_counter() - t)
    monkeypatch.delenv(rulebook.PARSE_ONLY)
    warm = []
    for _ in range(3):
        t = time.perf_counter()
        check_site(site, facts)
        warm.append(time.perf_counter() - t)
    assert min(warm) < 0.8 * min(cold), (warm, cold)      # ~0.4x in practice
