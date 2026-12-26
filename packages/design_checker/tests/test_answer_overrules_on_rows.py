"""An answer that overrules Gordium's reading, on the rows the architect sees (GOD-198): a state law's row and a
zoning row need review, their reason the answer and the reading, never the formula's pass; another rule's rows
(also_decides) only where the reading's `when` holds. Plain code, no AI."""

import copy
import sys

import pytest

from design_checker import check, egress, present
from rule_format.rulebook import REPO

sys.path.insert(0, str(REPO / "packages/design_checker/tests"))
import test_every_reading as ev                       # noqa: E402
import test_readings_on_rows as on_rows               # noqa: E402

ANSWER = "No: the 125 ft holds in every Group R-3."
SAID = f'"{ANSWER}"'


def _answered(rule: dict, finding: str, answer: str = ANSWER, **more) -> dict:
    rule = copy.deepcopy(rule)
    f = next(x for x in rule["findings"] if x.get("id") == finding)
    rule["answers"] = [{"question": f["question"], "answer": answer, "answered_by": "jane_doe",
                        "answered_on": "2026-12-24", **more}]
    return rule


def _egress(holder: dict, system: str, travel: float, group: str = "R-3") -> dict:
    """{rule id: (its answer, its rows)} for one story, as egress._law_items checks it, with this 1006.2.2.6 rule."""
    law = {**on_rows.BUILDING, "rules": [on_rows.RULES[on_rows.TABLE], holder], "problems": []}
    story = {"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": travel,
                                                         "story_assembly_seating_possible": False}}
    measured = {"parts": {"story": [copy.deepcopy(story)]}, "problems": [], "not_checked": []}
    rows, results = [], {}
    items = egress._law_items(law, measured, on_rows._values(system, group), on_rows.BUILDING["kinds"], rows,
                              results)
    return {r: (results.get(r), [i for i in items if i.get("rule") == r]) for r in (on_rows.TABLE, on_rows.R13D)}


def test_an_answer_against_the_13d_reading_puts_the_sprinklered_r3s_pass_in_review():
    """The pin (GOD-198): an R-3 with an NFPA 13 system and 200 ft of travel passes Table 1017.2's row only on the 13D
    reading (read literally, 1006.2.2.6 caps it at 125 ft). An answer that doesn't pick the reading: the row needs
    review, its reason the answer and the reading, never "complies"; the rule's one answer too."""
    plain = on_rows.RULES[on_rows.R13D]
    assert _egress(plain, "nfpa_13", 200)[on_rows.TABLE][0] == "pass"
    got = _egress(_answered(plain, "nfpa_13d_installed"), "nfpa_13", 200)
    outcome, (item,) = got[on_rows.TABLE]
    assert outcome == "needs_review" and item["status"] == present.REVIEW
    assert item["reason"].startswith("Level 1: jane_doe answered the question Gordium's reading (1006.2.2.6) "
                                     "settles, on 2026-12-24: " + SAID), item["reason"]
    assert "1006.2.2.6's travel limits (125 ft for R-3, 75 ft for R-4) apply only where" in item["reason"]
    assert "complies" not in item["reason"].lower() and "250" not in item["reason"]
    assert not (item.get("open") or {}).get("measures")            # nothing to enter would settle it
    # the answer shows in the detail, in place of the reading (GOD-184)
    assert [r["kind"] for r in item["detail"]["readings"]] == ["answer"]


@pytest.mark.parametrize("group, system", [("M", "nfpa_13"), ("R-3", "nfpa_13d")])
def test_a_row_the_reading_does_not_decide_keeps_its_result(group, system):
    """A store's row, and an R-3 with a 13D system (125 ft under either reading), never rest on the reading: their
    result is the formula's, the answer or not."""
    plain = _egress(on_rows.RULES[on_rows.R13D], system, 100, group)[on_rows.TABLE]
    got = _egress(_answered(on_rows.RULES[on_rows.R13D], "nfpa_13d_installed"), system, 100, group)[on_rows.TABLE]
    assert got[0] == plain[0] and [i["status"] for i in got[1]] == [i["status"] for i in plain[1]]
    assert all("jane_doe" not in (i.get("reason") or "") for i in got[1])


def test_an_answer_that_picks_the_reading_keeps_the_pass():
    got = _egress(_answered(on_rows.RULES[on_rows.R13D], "nfpa_13d_installed", reading="nfpa_13d_installed"),
                  "nfpa_13", 200)
    assert got[on_rows.TABLE][0] == "pass"


def test_the_readings_own_rule_needs_review_with_the_answer():
    """1006.2.2.6's own row: an R-3 with 13D and 100 ft passes on the formula; overruled, it needs review."""
    assert _egress(on_rows.RULES[on_rows.R13D], "nfpa_13d", 100)[on_rows.R13D][0] == "pass"
    outcome, items = _egress(_answered(on_rows.RULES[on_rows.R13D], "nfpa_13d_installed"), "nfpa_13d", 100)[
        on_rows.R13D]
    assert outcome == "needs_review" and items and all(i["status"] == present.REVIEW for i in items)
    assert all(SAID in i["reason"] for i in items)


# ---- a zoning row ------------------------------------------------------------------------------------------------

COVERAGE, HEIGHT = "R-1b.lot_coverage", "R-1b.height"


@pytest.fixture
def answered_book(monkeypatch):
    """The checker reading R-1b with an answer on lot coverage's reading (parts wholly below ground), and the reading
    also deciding the height rule (a stand-in for another rule's row), through the bytes the report reads."""
    from project_report import report
    real_joined = report.joined_rulebook
    state = {"reading": None, "also": False}

    def changed(book):
        if not (isinstance(book, dict) and "rules" in book):
            return book
        book = copy.deepcopy(book)
        for i, r in enumerate(book["rules"]):
            if r["id"] == COVERAGE:
                more = {"reading": state["reading"]} if state["reading"] else {}
                r = _answered(r, "below_ground_not_counted", "Parts below ground count.", **more)
                if state["also"]:
                    next(f for f in r["findings"] if f.get("id") == "below_ground_not_counted")["also_decides"] = [
                        HEIGHT]
                book["rules"][i] = r
        return book

    monkeypatch.setattr(report, "joined_rulebook", lambda book, files: changed(real_joined(book, files)))
    return state


def _house():
    return ev.run(ev.floors(15, 30, 45, 70, 2))


def test_a_zoning_rows_pass_on_an_overruled_reading_needs_review(answered_book):
    """R-1b's lot coverage passes a small house; an answer that overrules its reading puts it in review, with the
    answer and the reading as its reason, and the checker's own verdict agrees (never "complies")."""
    answered_book["reading"] = "below_ground_not_counted"
    assert ev.status(_house(), COVERAGE) == present.COMPLIES              # an exact pick keeps the pass
    answered_book["reading"] = None
    got = _house()
    assert ev.status(got, COVERAGE) == present.REVIEW
    (item,) = ev.rows(got, COVERAGE)
    assert '"Parts below ground count."' in item["reason"], item["reason"]
    # review round 2: the reason is the answer and the reading alone, and nothing of the formula's is shown (its
    # limit, margin, working, the reading it applied), which read as complying with room to spare
    assert item["reason"].endswith("until Gordium's rule is updated to the answer."), item["reason"]
    assert (item["required"], item["margin"], item["detail"]["line"], item["detail"]["calc"]) == ("", "", "", None)
    assert not item.get("delta") and not item.get("how_far") and not item["detail"].get("basis")
    assert ev.status(got, HEIGHT) == present.COMPLIES                     # another rule: untouched


def test_a_zoning_row_another_rules_overruled_reading_decides_needs_review(answered_book):
    answered_book["also"] = True
    got = _house()
    assert ev.status(got, HEIGHT) == present.REVIEW
    (item,) = ev.rows(got, HEIGHT)
    assert '"Parts below ground count."' in item["reason"], item["reason"]
    # the reading is lot coverage's: its section is named as the row's detail names it ("Answered (<section>): …",
    # here none: lot coverage quotes the district chart, which has no sections), review round 1
    (shown,) = [r["text"] for r in item["detail"]["readings"] if r["kind"] == "answer"]
    where = shown[len("Answered"):shown.index(": ")]
    assert f"answered the question Gordium's reading{where} settles" in item["reason"], (shown, item["reason"])


def test_the_project_report_row_says_so_too(answered_book):
    """The project report (and the permit sheets it feeds) reads the same: needs review, the answer its reason."""
    from project_report import report
    cols = report.OUTPUT_HEADERS + report.OUTPUT_EXTRA
    t = report.tables(REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/spreadsheet_design.yaml")
    row = next(r for r in t["output"] + t["not_applicable"] if r[cols.index("Rule id")] == COVERAGE)
    assert row[cols.index("Error")] == report.RESULT["needs_review"]
    assert '"Parts below ground count."' in row[cols.index("Why it needs review")]
    assert COVERAGE in t["overruled"]


def test_an_overruled_whole_building_flag_asks_for_nothing_and_says_why():
    """Review round 1: a whole-building flag whose reading an answer overrules needs review whatever is stated, so it
    asks for no fact (its waiting facts would say "not stated" though none can settle it); its reason is the answer."""
    flag = copy.deepcopy(on_rows.RULES["general.bc_308_5_classification"])
    assert egress._flag_item(on_rows.BUILDING, flag, "k", {}, on_rows.BUILDING["kinds"], {}, frozenset()).get(
        "waiting_facts")                                                  # it asks, unanswered
    flag["findings"] = [{"kind": "reading", "id": "applies", "question": "Does it apply?",
                         "answer": "Gordium reads it as applying to care facilities.", "sources": []}]
    flag["answers"] = [{"question": "Does it apply?", "answer": "Not here.", "answered_by": "jane_doe",
                        "answered_on": "2026-12-24"}]
    got = egress._flag_item(on_rows.BUILDING, flag, "k", {}, on_rows.BUILDING["kinds"], {}, frozenset())
    assert got["status"] == present.REVIEW and not got.get("waiting_facts") and not got.get("clashes")
    assert '"Not here."' in got["reason"] and "Gordium reads it as applying to care facilities" in got["reason"]


# ---- review round 1: what other rules read from an overruled rule's formula ---------------------------------------

def _overrule(rule: dict, question: str = "Is it measured so?") -> dict:
    rule = copy.deepcopy(rule)
    rule["findings"] = (rule.get("findings") or []) + [
        {"id": "r1", "question": question, "kind": "reading", "answer": "Gordium reads it so.", "sources": [],
         "strength": "strong", "confirm_with": "the architects"}]
    rule["answers"] = [{"question": question, "answer": "No, something else.", "answered_by": "jane_doe",
                        "answered_on": "2026-12-24"}]
    return rule


def test_an_overruled_opening_limit_never_counts_an_opening_compliant():
    """1031.2 counts the sleeping room's compliant openings by 1031.3.1's (and the others') limits. With 1031.3.1's
    reading overruled its limit isn't known, so no opening counts and 1031.2's row can't pass on the old formula."""
    import test_building_escape_openings as t
    from design_checker import escape_openings
    from rule_format import parts as part_rules
    from rule_format.rulebook import Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    base = {r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]}
    area, where = "general.bc_1031_3_1_escape_opening_min_area", "general.bc_1031_2_escape_opening_where_required"
    allowed = Context.for_jurisdiction(ny).allowed()

    def room(rules):
        one = {"id": "L1", "measures": {"story_exit_count": 1, "story_fourth_or_higher_above_grade_plane": False}}
        parts, desc = t._parts(story=one, openings=[{"id": "w", "within": "b", "measures": dict(t.GOOD)}])
        escape_openings.link(parts, desc, list(rules.values()))
        given = {"occupancy_group": "R-3", **{f"sprinklered_903_3_1_{n}": False for n in (1, 2, 3)}}
        return [r["outcome"] for r in part_rules.rows(rules[where], parts, given, allowed)]

    assert room(base) == ["pass"]
    assert escape_openings.limits(list({**base, area: _overrule(base[area])}.values())) == []
    assert "pass" not in room({**base, area: _overrule(base[area])})


def test_an_overruled_separation_check_never_counts_two_exits():
    """1031.2 reads whether a sleeping room's story has one exit from 1007.1.1's check: overruled, it isn't known."""
    import test_building_escape_openings as t
    from design_checker import escape_openings
    sep = t._separation()
    assert escape_openings._separation_check(sep) is not None
    assert escape_openings._separation_check([_overrule(sep[0]), *sep[1:]]) is None


def test_a_when_on_a_parts_own_measure_is_answered_by_the_part():
    """Review round 1: the `when` is worked out with the part's own measures described, so a row its values rule out
    keeps its result (never every row of the rule in review)."""
    holder = _answered(on_rows.RULES[on_rows.R13D], "nfpa_13d_installed")
    f = next(x for x in holder["findings"] if x.get("id") == "nfpa_13d_installed")
    f["also_decides"] = [{"rule": on_rows.TABLE, "when": "egress_travel_distance > 125"}]
    assert _egress(holder, "nfpa_13", 100, "M")[on_rows.TABLE][0] == "pass"
    assert _egress(holder, "nfpa_13", 200, "M")[on_rows.TABLE][0] == "needs_review"



def test_the_report_names_the_section_of_another_rules_reading(answered_book, monkeypatch):
    """Review round 1: the report's reason on another rule's row names the section that holds the reading, as the
    Building Code's rows do (here a stand-in section, as the chart R-1b quotes has none)."""
    from project_report import report
    monkeypatch.setattr(report, "sections_lookup", lambda j: lambda file, page, line: "§325-8A")
    answered_book["also"] = True
    cols = report.OUTPUT_HEADERS + report.OUTPUT_EXTRA
    t = report.tables(REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/spreadsheet_design.yaml")
    row = next(r for r in t["output"] + t["not_applicable"] if r[cols.index("Rule id")] == HEIGHT)
    assert "Gordium's reading (§325-8A) settles" in row[cols.index("Why it needs review")]
    own = next(r for r in t["output"] + t["not_applicable"] if r[cols.index("Rule id")] == COVERAGE)
    assert "Gordium's reading settles" in own[cols.index("Why it needs review")]      # its own: no section


def test_an_overruled_part_row_keeps_its_laws_sources():
    """Review round 2: an overruled Building Code row keeps its law's quotes and their files, as every row does."""
    plain = _egress(on_rows.RULES[on_rows.R13D], "nfpa_13", 200)[on_rows.TABLE][1][0]
    over = _egress(_answered(on_rows.RULES[on_rows.R13D], "nfpa_13d_installed"), "nfpa_13", 200)[on_rows.TABLE][1][0]
    assert over["detail"]["sources"] and over["detail"]["sources"] == plain["detail"]["sources"]


def test_another_rules_overruled_reading_stops_what_is_read_from_this_rules_formula():
    """Review round 2: a reading whose also_decides names an opening's limit (or a zoning yard) overrules what other
    code reads from that formula too: no opening counts compliant, no envelope is drawn."""
    from design_checker import escape_openings
    from envelope_builder import envelope as env
    from rule_format.rulebook import load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    base = {r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]}
    holder = _overrule(base[on_rows.R13D])
    holder["findings"][-1]["also_decides"] = ["general.bc_1031_3_1_escape_opening_min_area"]
    assert escape_openings.limits(list(base.values()))
    assert escape_openings.limits([*[r for i, r in base.items() if i != on_rows.R13D], holder]) == []
    sys.path.insert(0, str(REPO / "packages/envelope_builder/tests"))
    import test_envelope as te
    site = {"lot": te.lot([(0, 0), (73, 0), (73, 100), (0, 100)]), "buildings": [te.box(10, 30, 63, 65)], "problems": []}
    m = te.measure(site, te.FACTS)
    reading = {"id": "r1", "question": "Q?", "kind": "reading", "answer": "A.", "also_decides": ["front"]}
    other = {"id": "other", "check": "building_height <= 99", "findings": [reading],
             "answers": [{"question": "Q?", "answer": "No.", "answered_by": "jane_doe", "answered_on": "2026-12-24"}]}
    assert env.envelope(site, te.FACTS, m, te.R1B)["outline"] is not None
    got = env.envelope(site, te.FACTS, m, [*te.R1B, other])
    assert got["outline"] is None and any(n.startswith("front: an answer overrules") for n in got["notes"])


# ---- review round 3 ---------------------------------------------------------------------------------------------

def test_no_starting_building_is_sized_to_an_overruled_stories_limit():
    """The starting building takes its stories from R-1b's stories rule, which the envelope doesn't read: with that
    rule's reading overruled, no starting building is drawn (never 3 stories the answer may make fewer), and it
    says why; an answer that picks the reading keeps it."""
    from envelope_builder import start
    from rule_format.rulebook import load
    from model_measurement.places.ithaca_city.measure import measure
    rules = load(REPO / "regulations/jurisdictions/new_york/ithaca_city/5_zoning_rules/R-1b.yaml")["rules"]
    lot = [(0, 0), (73, 0), (73, 90), (0, 90)]
    site = {"units": "ft", "problems": [], "buildings": [],
            "lot": {"id": "lot", "edges": [{"points": [list(lot[i]), list(lot[(i + 1) % 4])], "curved": False}
                                           for i in range(4)]}}
    facts = {**ev.FACTS, "street_line": [[[0, 0], [73, 0]]]}
    m = measure(site, facts)
    plain = start.largest_legal_building(site, facts, m, rules)
    assert plain["floors"], plain["notes"]
    over = [_overrule(r) if r["id"] == "R-1b.stories" else r for r in rules]
    got = start.largest_legal_building(site, facts, m, over)
    assert got["floors"] == [] and any(n.startswith("R-1b.stories: an answer overrules") for n in got["notes"])
    picked = [r if r["id"] != "R-1b.stories" else {**r, "answers": [{**r["answers"][0], "reading": "r1"}]}
              for r in over]
    assert start.largest_legal_building(site, facts, m, picked)["stories"] == plain["stories"]


def test_the_report_prints_no_limit_beside_an_overruled_row(answered_book):
    from project_report import report
    cols = report.OUTPUT_HEADERS + report.OUTPUT_EXTRA
    t = report.tables(REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/spreadsheet_design.yaml")
    row = next(r for r in t["output"] + t["not_applicable"] if r[cols.index("Rule id")] == COVERAGE)
    assert row[cols.index("Table limit")] == "" and row[cols.index("Proposed")] != ""


def test_a_building_off_the_lot_keeps_its_fail_and_its_advice_when_overruled(answered_book):
    """A building partly on the next lot fails whatever the answer says: an overruled row keeps the crossing's own
    words and its "move it back" advice, never "its result isn't taken" beside "does not comply"."""
    got = ev.run(ev.floors(-5, 30, 25, 70, 2))
    (item,) = ev.rows(got, COVERAGE)
    assert item["status"] == present.FAILS and "move it back onto the lot" in (item.get("hint") or "")
    assert "isn't taken" not in item["reason"], item["reason"]


# ---- review round 4 ---------------------------------------------------------------------------------------------

def _overrule_on_r1b(monkeypatch, target):
    from project_report import report
    real = report.joined_rulebook
    monkeypatch.setattr(report, "joined_rulebook", lambda b, *a, **k: (
        lambda book: dict(book, rules=[_overrule(r) if r["id"] == target else r for r in book["rules"]])
        if isinstance(book, dict) and "rules" in book else book)(real(b, *a, **k)))


@pytest.mark.parametrize("surveyed", [True, False])
def test_a_height_bonus_raises_no_yard_an_answer_overrules(monkeypatch, surveyed):
    """A 36 ft house complies by §325-16C's bonus, which raises every yard's minimum; an overruled front yard row
    is given none of it back (the raised required, margin, limit line), and keeps the answer as its reason."""
    _overrule_on_r1b(monkeypatch, "R-1b.front_yard")
    got = ev.run(ev.floors(15, 30, 45, 70, 2, h=18.0), lot_surveyed=surveyed)
    (item,) = ev.rows(got, "R-1b.front_yard")
    assert (item["required"], item["margin"], item["limit_ft"], item["detail"]["line"]) == ("", "", None, "")
    assert not item.get("delta") and not item.get("how_far") and "_overruled" not in item
    assert item["reason"].endswith("until Gordium's rule is updated to the answer."), item["reason"]


def test_an_overruled_height_rows_section_draws_no_limit(monkeypatch):
    _overrule_on_r1b(monkeypatch, "R-1b.height")
    (item,) = ev.rows(ev.run(ev.floors(15, 30, 45, 70, 2)), "R-1b.height")
    assert item["detail"]["diagram"]["limit"] is None and item["detail"]["diagram"]["text"]["limit"] == "—"


def test_the_reports_parameters_leave_out_an_overruled_rules_limit(answered_book):
    from project_report import report
    t = report.tables(REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/spreadsheet_design.yaml")
    assert COVERAGE not in {p[3] for p in t["parameters"]}
    assert t["parameters"]


def test_setup_counts_no_row_another_rules_overruled_reading_decides():
    """Setup says which rows a fact settles; a row another rule's overruled reading decides needs review whatever
    the fact says, so it isn't counted (never a pass: only a question's count)."""
    from design_checker import code_scope, set_aside, setup_facts
    from rule_format import parts as rule_parts
    building = {"occupancy_groups": ["R-3"], "sprinkler_system": "none"}
    values = {**code_scope.building_measures(building), set_aside.GIVEN: code_scope._given(building)[0]}
    story = {"id": "L1", "name": "Level 1",
             "measures": {"egress_travel_distance": 20.0, "story_assembly_seating_possible": False}}
    rules = copy.deepcopy(on_rows.BUILDING["rules"])
    law = {**on_rows.BUILDING, "rules": rules, "problems": []}

    def detail():
        return setup_facts.settling_detail(law, {"parts": {"story": [copy.deepcopy(story)]}, "problems": [],
                                                 "not_checked": []}, values, on_rows.BUILDING["kinds"], building,
                                           None, None)
    ids = {r["id"]: r for r in rules}
    fact, rid = next((f, rid) for f, e in detail().items() for rid in sorted(e["alone"])
                     if rule_parts.is_part_rule(ids[rid]) and ids[rid].get("kind") != "flag")
    holder = next(x for x in rules if x.get("id") != rid and x.get("kind") != "flag" and not x.get("answers"))
    holder["findings"] = [*(holder.get("findings") or []), {"kind": "reading", "id": "zz", "question": "Q zz?",
                                                            "answer": "Gordium reads it so.", "also_decides": [rid]}]
    holder["answers"] = [{"question": "Q zz?", "answer": "No.", "answered_by": "jane_doe",
                          "answered_on": "2026-12-24"}]
    got = detail()
    assert rid not in got.get(fact, {}).get("alone", set()) and rid not in got.get(fact, {}).get("together", {})


# ---- review round 5 ---------------------------------------------------------------------------------------------

def test_the_use_dropdown_marks_nothing_from_a_use_rule_an_answer_overrules():
    """The Use dropdown's permitted / special-permit marks are R-1b.use's lists, read by its chart_marks reading;
    with that reading overruled none is marked (the Use row's reason says why), never "permitted" from it."""
    from design_checker import check
    from rule_format.rulebook import load
    rules = load(REPO / "regulations/jurisdictions/new_york/ithaca_city/5_zoning_rules/R-1b.yaml")["rules"]
    names = {"one_family_detached": "One-family dwelling", "cemetery": "Cemetery", "school": "School"}
    plain = {c["id"]: c["permitted"] for c in check.use_choices(rules, names, "R-1b")}
    assert True in plain.values() and False in plain.values()
    use = next(r for r in rules if r["id"] == "R-1b.use")
    reading = next(f for f in use["findings"] if f.get("kind") == "reading")
    over = [{**r, "answers": [{"question": reading["question"], "answer": "The dot means a special permit.",
                               "answered_by": "jane_doe", "answered_on": "2026-12-24"}]} if r is use else r
            for r in rules]
    got = check.use_choices(over, names, "R-1b")
    assert {c["id"] for c in got} == set(names) and all(c["permitted"] is None and c["note"] is None for c in got)


def test_a_building_off_the_lot_shows_none_of_an_overruled_formulas_figures(monkeypatch):
    """Round 5: the crossing's fail and advice stay on an overruled row, and nothing of the formula (the 35 ft
    limit, the margin, the line, the section's limit line)."""
    _overrule_on_r1b(monkeypatch, "R-1b.height")
    (item,) = ev.rows(ev.run(ev.floors(-5, 30, 25, 70, 2, h=18.0)), "R-1b.height")
    assert item["status"] == present.FAILS and "move it back onto the lot" in (item.get("hint") or "")
    assert (item["required"], item["margin"], item["limit_ft"], item["detail"]["line"]) == ("", "", None, "")
    assert not item.get("delta") and item["detail"]["diagram"]["limit"] is None
