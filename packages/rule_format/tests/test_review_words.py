"""The architect sees "review", never "check by hand" (Ben, 2026-12-19; GOD-35): the City of Ithaca's rulebooks say
it in every text the architect reads (a rule's title, notes, review reasons, examples' notes and research notes).
Words for a physical action or a sum stay ("worked out by hand", "added up by hand", "count the spaces by hand").
And a note never says it twice ("needs review; review it", review round 1 of GOD-35)."""

import re

from rule_format.rulebook import REPO, load, rulebook_paths, rules_folder

ITHACA = REPO / "regulations/jurisdictions/new_york/ithaca_city"
CHECK_BY_HAND = re.compile(r"\bcheck(?:s|ed)?\b[^.;:]{0,40}\bby hand\b", re.I)
SAID_TWICE = re.compile(r"needs review[;,:]?\s+review\b", re.I)


def _texts(rule: dict):
    yield "title", rule.get("title")
    yield "notes", rule.get("notes")
    for n, w in enumerate(rule.get("review_when") or [], 1):
        yield f"review_when {n} reason", w.get("reason") if isinstance(w, dict) else None
    for n, e in enumerate(rule.get("examples") or [], 1):
        yield f"example {n} note", e.get("note") if isinstance(e, dict) else None
    for n, r in enumerate(rule.get("research") or [], 1):
        if isinstance(r, dict):
            for k, v in r.items():
                yield f"research {n} {k}", v if isinstance(v, str) else None


def _problems(pattern) -> list[str]:
    books = rulebook_paths(rules_folder(ITHACA))
    assert books
    out = []
    for path in books:
        for rule in load(path).get("rules") or []:
            for where, text in _texts(rule):
                if isinstance(text, str) and pattern.search(" ".join(text.split())):
                    out.append(f"{rule.get('id')}: {where}")
    return out


def test_ithacas_rulebooks_say_review_never_check_by_hand():
    assert _problems(CHECK_BY_HAND) == []


def test_a_note_never_says_review_twice():
    assert _problems(SAID_TWICE) == []


def test_the_patterns_catch_the_old_words_and_keep_the_measuring_ones():
    assert CHECK_BY_HAND.search("held to its own lot size; check by hand.")
    assert CHECK_BY_HAND.search("Accessory dwelling unit: §325-28's limits, checked by hand")
    assert CHECK_BY_HAND.search("check it by hand under chart p.3 note 2")
    assert not CHECK_BY_HAND.search("NEEDS REVIEW, worked out by hand under §325-21")
    assert not CHECK_BY_HAND.search("lot gets this flag: count the spaces by hand.")
    assert SAID_TWICE.search("so this always needs review; review it under chart p.3 note 2")
    assert not SAID_TWICE.search("so this always needs review against chart p.3 note 2")
