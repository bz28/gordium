"""The same counts in the pane, the ribbon badge, the Summary and Excel (Ben, after the client-model eval of 2026-12-08),
on the workbook's side: Codes summary gives each code book the line the Revit pane gives it (present.book_line, a copy of
ResultViews.CodeTree's line), and the headline names a whole code book it doesn't check (present.verdict_line, as
CalmPane.CountLine). The eval found Codes summary saying 73 Residential Code rules where the pane and the Summary said
128 (it set apart the rules all of whose places Gordium can't read), 3 fewer Building Code rules on every model, and the
headline saying "1 not checked yet" without saying what.

Checked on the real permit models (test_data/permit_models, recorded in Revit, each at its own Buffalo address as the
add-in sends it now), every expected value counted here from the answer's own items, never from Gordium's words; the
C# side (SameCountsEverywhereTests.cs) runs both copies on the same answers and holds them word for word."""

import re
import sys
from pathlib import Path

import pytest

from design_checker.check import check_description
from design_checker import present

sys.path.insert(0, str(Path(__file__).parent))
from test_address_decides_codes import BC, EB, RC, _in_buffalo, _request  # noqa: E402

ADDRESSES = {"288_linwood_ave": "288 Linwood Ave, Buffalo, NY 14209",
             "422_auburn_ave": "422 Auburn Ave, Buffalo, NY 14213",
             "385_rhode_island": "385 Rhode Island St, Buffalo, NY 14213",
             "365_connecticut": "365 Connecticut St, Buffalo, NY 14213"}


@pytest.fixture(scope="module", params=sorted(ADDRESSES))
def view(request):
    d = _request(request.param)
    return check_description(d["site"], _in_buffalo(d["facts"], ADDRESSES[request.param]), None, None,
                             interior=d["interior"])["view"]


WORST = ["does_not_comply", "needs_review", "not_checked", "met_as_stated", "complies", "not_applicable"]


def _worst_by_rule(items: list[dict]) -> dict:
    """Each rule (its id where it has none) at the worst status of its places, counted here from the items alone."""
    worst = {}
    for i in items:
        key = i.get("rule") if i.get("rule") not in (None, "", "—") else i["id"]
        status = i["status"] if i["status"] in WORST else "needs_review"
        if status in ("not_applicable", "met_as_stated") and not str(i.get("reason") or "").strip():
            status = "needs_review"
        if key not in worst or WORST.index(status) < WORST.index(worst[key]):
            worst[key] = status
    return worst


def test_codes_summary_counts_each_books_rules_every_one_once_as_the_pane(view):
    said = {s["key"]: s["summary"] for s in present.export_view(view)["sections"]}
    for law in (RC, BC, EB):
        mine = [i for i in view["items"] if i.get("law_key") == law]
        if not mine:
            continue
        worst = _worst_by_rule(mine)
        review = sum(1 for w in worst.values() if w == "needs_review")
        aside = sum(1 for w in worst.values() if w == "not_applicable")
        line = said[law]
        # every rule of the book in review counted, those Gordium can't read included: never "73" beside the pane's 128
        assert line.startswith(f"{review} rules need review"), (law, line)
        assert (f" · {aside} don't apply" in line) == (aside > 0), (law, line)
        assert "(" not in line.split(" · ")[0], line          # rules, as the pane says them: no places in brackets
        assert "parts not read yet" not in line, line           # nothing counted twice beside the rules
    # the books' rules in review add up to the headline's: every rule of every book needs input or is for architect review
    numbers = [int(n) for n in re.findall(r"(\d+) (?:rules? )?(?:needs? input|for architect review)", present.export_line(view))]
    books = sum(sum(1 for w in _worst_by_rule([i for i in view["items"] if i.get("law_key") == law]).values()
                    if w == "needs_review") for law in (RC, BC, EB))
    assert sum(numbers) == books


def test_a_whole_book_not_checked_is_said_why_never_one_rule(view):
    """Review round 1: the local zoning's line said "1 rule not checked yet" beside the verdict's "Local zoning: not
    checked". Its line is why, as the check says it; the workbook's zoning section says the same."""
    zoning = [i for i in view["items"] if not i.get("law_key")]
    assert [i["name"] for i in zoning] == ["Local zoning: not checked"]
    line = present.book_line(zoning, None)
    assert line == zoning[0]["reason"] and line.startswith("Gordium has no zoning rulebook")
    assert {s["key"]: s["summary"] for s in present.export_view(view)["sections"]}["zoning"] == line
    # a state book left out in Setup, likewise (its line of no rule, code_books.left_out_item)
    left = {**zoning[0], "id": "code_books.left_out#x", "law_key": "x", "reason": "Left out in Setup"}
    assert present.book_line([left], None) == "Left out in Setup"


def test_the_headline_names_the_local_zoning_it_doesnt_check(view):
    line = present.export_line(view)
    assert line.endswith(" · Local zoning: not checked"), line
    assert "not checked yet" not in line, line                 # never "1 not checked yet", unnamed
    title, words = present.verdict(view["items"], view.get("state"))
    assert title == "Needs review" and words in line


def _item(i, status, law="bc", rule=None, section=None, chapter=None):
    out = {"id": i, "rule": rule or i, "status": status, "reason": "r", "group": "law", "law_key": law, "name": i}
    if chapter:
        out["in_code"] = {"document": "Book", "chapter": chapter, "section": section}
    return out


def test_a_books_line_says_the_parts_not_checked_as_the_pane_does():
    """A book of four chapters and an appendix, counted by hand: chapter 1 holds a rule in section 101, whole, and section
    102 has no rule and something to check (a part of the others not checked); chapter 2 holds no rule and every section
    of it is a definition brought in whole (nothing to check); chapters 3 and 4 and appendix A hold no rule."""
    def sec(n, coverage="rules", whole=True):
        return {"number": n, "coverage": coverage, "whole": whole, "pieces": []}
    book = {"key": "bc", "document": "Book", "chapters": [
        {"number": "1", "kind": "chapter", "sections": [sec("101"), sec("102", "not_checked_yet")]},
        {"number": "2", "kind": "chapter", "sections": [sec("201", "not_for_checking")]},
        {"number": "3", "kind": "chapter", "sections": [sec("301", "not_brought_in", False)]},
        {"number": "4", "kind": "chapter", "sections": []},
        {"number": "A", "kind": "appendix", "sections": [sec("A101", "not_checked_yet")]}]}
    items = [_item("a", "needs_review", chapter="1", section="101"), _item("b", "needs_review", chapter="1", section="101"),
             _item("b2", "needs_review", rule="b"), _item("c", "not_applicable", chapter="1", section="101")]
    assert present.book_line(items, book) == \
        "2 rules need review · 1 doesn't apply · 2 chapters not checked yet · 1 appendix not checked yet, nor parts of the others"
    # the rule's own section only partly brought in: still a part of it not checked
    book["chapters"][0]["sections"] = [sec("101", whole=False)]
    assert present.book_line(items, book).endswith("1 appendix not checked yet, nor parts of the others")
    # every other chapter checked or nothing to check: the parts inside said alone
    book["chapters"] = book["chapters"][:2]
    assert present.book_line(items, book) == "2 rules need review · 1 doesn't apply · parts inside not checked yet"
    # a book with no contents (the Existing Building Code's aren't read yet): its rules alone
    assert present.book_line(items, None) == "2 rules need review · 1 doesn't apply"
