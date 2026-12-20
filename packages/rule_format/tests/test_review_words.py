"""The architect sees "review", never "check by hand" (Ben, 2026-12-19; GOD-35): the City of Ithaca's rulebooks say
it in every text of a rule (title, notes, review reasons, examples' notes, open questions, findings, answers,
research) and in the coverage files' notes. Left out: the city's own words (`sources`), the change history
(`revised`, which quotes the old words on purpose) and the formulas. Words for a physical action or a sum stay
("worked out by hand", "added up by hand", "count the spaces by hand"). And a note never says it twice ("needs
review; review it", review round 1 of GOD-35). (not_checked_yet.yaml's overlays line is reworded by #550, GOD-34.)"""

import re

from rule_format.rulebook import REPO, load, rulebook_paths, rules_folder

ITHACA = REPO / "regulations/jurisdictions/new_york/ithaca_city"
COVERAGE = ("residential_coverage.yaml", "commercial_coverage.yaml", "central_business_coverage.yaml")
# "check", "checks", "checked" or "checking", then "by hand" later in the same sentence: a "." ends it only before a
# space, so "chart p.3" doesn't (review round 2)
CHECK_BY_HAND = re.compile(r"\bcheck(?:s|ed|ing)?\b(?:[^.;:]|\.(?=\S)){0,80}?\bby hand\b", re.I)
SAID_TWICE = re.compile(r"needs review[;,:]?\s+review\b", re.I)
NOT_SHOWN = {"sources", "revised", "id", "check", "applies_when", "met_when", "when", "given", "drafted_by"}


def _texts(x, key=None):
    """Every text under x, with the key it is under, skipping NOT_SHOWN."""
    if key in NOT_SHOWN:
        return
    if isinstance(x, dict):
        for k, v in x.items():
            yield from _texts(v, k)
    elif isinstance(x, list):
        for v in x:
            yield from _texts(v, key)
    elif isinstance(x, str):
        yield key, " ".join(x.split())


def _problems(pattern) -> list[str]:
    books = rulebook_paths(rules_folder(ITHACA))
    assert books
    out = []
    for path in books:
        for rule in load(path).get("rules") or []:
            out += [f"{rule.get('id')}: {k}" for k, t in _texts(rule) if pattern.search(t)]
    for name in COVERAGE:
        out += [f"{name}: {k}" for k, t in _texts(load(ITHACA / name)) if pattern.search(t)]
    return out


def test_ithacas_rulebooks_say_review_never_check_by_hand():
    assert _problems(CHECK_BY_HAND) == []


def test_a_note_never_says_review_twice():
    assert _problems(SAID_TWICE) == []


def test_the_patterns_catch_the_old_words_and_keep_the_measuring_ones():
    for said in ("held to its own lot size; check by hand.", "Accessory dwelling unit: §325-28's limits, checked by hand",
                 "check it by hand under chart p.3 note 2", "check it under chart p.3 note 2 by hand",
                 "checking it by hand", "check the side yard of the lot next door against the chart by hand",
                 "this one is checked by hand with them."):
        assert CHECK_BY_HAND.search(said), said
    for said in ("NEEDS REVIEW, worked out by hand under §325-21", "lot gets this flag: count the spaces by hand.",
                 "Not checked yet: Gordium doesn't measure it. Worked by hand: 1,200 sf", "added up by hand"):
        assert not CHECK_BY_HAND.search(said), said
    assert SAID_TWICE.search("so this always needs review; review it under chart p.3 note 2")
    assert not SAID_TWICE.search("so this always needs review against chart p.3 note 2")


def test_it_reads_the_texts_a_rule_shows_and_skips_the_citys_words_and_the_history():
    rule = {"id": "X.a", "open_questions": ["check by hand?"], "findings": [{"answer": "check by hand"}],
            "research": [{"readings": [{"reading": "check by hand"}]}], "sources": [{"quote": "check by hand"}],
            "revised": [{"why": "never \"check by hand\""}]}
    assert sorted(k for k, t in _texts(rule) if CHECK_BY_HAND.search(t)) == ["answer", "open_questions", "reading"]
