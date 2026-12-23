"""New York's Building Code Chapter 5, the rules (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, B3): Table 504.4's
stories above grade plane by group, type of construction and sprinkler system. Every cell of the table is walked
against its rule: a number passes at it and fails one over (no special provision stated), UL passes, NP fails, and
the NS value of a row with note d (only for an existing building) is never a pass. The table here is typed from the
page images (pp.138-139) and agrees with the second reading's transcript row for row. Plain code, no AI."""

import json

import pytest

from rule_format import parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
TYPES = ["IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB"]
TABLE_504_4 = {
    "A-1": {"NS": "UL 5 3 2 3 2 3 3 3 3 2 1", "S": "UL 6 4 3 4 3 9 6 4 4 3 2"},
    "A-2": {"NS": "UL 11 3 2 3 2 3 3 3 3 2 1", "S": "UL 12 4 3 4 3 18 12 6 4 3 2"},
    "A-3": {"NS": "UL 11 3 2 3 2 3 3 3 3 2 1", "S": "UL 12 4 3 4 3 18 12 6 4 3 2"},
    "A-4": {"NS": "UL 11 3 2 3 2 3 3 3 3 2 1", "S": "UL 12 4 3 4 3 18 12 6 4 3 2"},
    "A-5": {"NS": "UL UL UL UL UL UL 1 1 1 UL UL UL", "S": "UL UL UL UL UL UL UL UL UL UL UL UL"},
    "B": {"NS": "UL 11 5 3 5 3 5 5 5 5 3 2", "S": "UL 12 6 4 6 4 18 12 9 6 4 3"},
    "E": {"NS": "UL 5 3 2 3 2 3 3 3 3 1 1", "S": "UL 6 4 3 4 3 9 6 4 4 2 2"},
    "F-1": {"NS": "UL 11 4 2 3 2 3 3 3 4 2 1", "S": "UL 12 5 3 4 3 10 7 5 5 3 2"},
    "F-2": {"NS": "UL 11 5 3 4 3 5 5 5 5 3 2", "S": "UL 12 6 4 5 4 12 8 6 6 4 3"},
    "H-1": {"NS": "1 1 1 1 1 1 NP NP NP 1 1 NP", "S": "1 1 1 1 1 1 1 1 1 1 1 NP"},
    "H-2": {"NS": "UL 3 2 1 2 1 1 1 1 2 1 1", "S": "UL 3 2 1 2 1 2 2 2 2 1 1"},
    "H-3": {"NS": "UL 6 4 2 4 2 3 3 3 4 2 1", "S": "UL 6 4 2 4 2 4 4 4 4 2 1"},
    "H-4": {"NS": "UL 7 5 3 5 3 5 5 5 5 3 2", "S": "UL 8 6 4 6 4 8 7 6 6 4 3"},
    "H-5": {"NS": "4 4 3 3 3 3 2 2 2 3 3 2", "S": "4 4 3 3 3 3 3 3 3 3 3 2"},
    "I-1 Condition 1": {"NS": "UL 9 4 3 4 3 4 4 4 4 3 2", "S": "UL 10 5 4 5 4 10 7 5 5 4 3"},
    "I-1 Condition 2": {"NS": "UL 9 4 3 4 3 3 3 3 4 3 2", "S": "UL 10 5 3 4 3 10 6 4 4 3 2"},
    "I-2": {"NS": "UL 4 2 1 1 NP NP NP NP 1 1 NP", "S": "UL 5 3 1 1 NP 7 5 1 1 1 NP"},
    "I-3": {"NS": "UL 4 2 1 2 1 2 2 2 2 2 1", "S": "UL 5 3 2 3 2 7 5 3 3 3 2"},
    "I-4": {"NS": "UL 5 3 2 3 2 3 3 3 3 1 1", "S": "UL 6 4 3 4 3 9 6 4 4 2 2"},
    "M": {"NS": "UL 11 4 2 4 2 4 4 4 4 3 1", "S": "UL 12 5 3 5 3 12 8 6 5 4 2"},
    "R-1": {"NS": "UL 11 4 4 4 4 4 4 4 4 3 2", "S13R": "4 4 4 4 4 4 4 4 4 4 4 3", "S": "UL 12 5 5 5 5 18 12 8 5 4 3"},
    "R-2": {"NS": "UL 11 4 4 4 4 4 4 4 4 3 2", "S13R": "4 4 4 4 4 4 4 4 4 4 4 3", "S": "UL 12 5 5 5 5 18 12 8 5 4 3"},
    "R-3": {"NS": "UL 11 4 4 4 4 4 4 4 4 3 3", "S13D": "4 4 4 4 4 4 4 4 4 4 3 3", "S13R": "4 4 4 4 4 4 4 4 4 4 4 4", "S": "UL 12 5 5 5 5 18 12 5 5 4 4"},
    "R-4": {"NS": "UL 11 4 4 4 4 4 4 4 4 3 2", "S13D": "4 4 4 4 4 4 4 4 4 4 3 2", "S13R": "4 4 4 4 4 4 4 4 4 4 4 3", "S": "UL 12 5 5 5 5 18 12 5 5 4 3"},
    "S-1": {"NS": "UL 11 4 2 3 2 4 4 4 4 3 1", "S": "UL 12 5 4 4 4 10 7 5 5 4 2"},
    "S-2": {"NS": "UL 11 5 3 4 3 4 4 4 5 4 2", "S": "UL 12 6 4 5 4 12 8 5 6 5 3"},
    "U": {"NS": "UL 5 4 2 3 2 4 4 4 4 2 1", "S": "UL 6 5 3 4 3 9 6 5 5 3 2"},
}
COLUMN = {"NS": {}, "S": {"sprinklered_903_3_1_1": True}, "S13R": {"sprinklered_903_3_1_2": True},
          "S13D": {"sprinklered_903_3_1_3": True}}
NOTE_D = ("H", "I", "R")         # rows whose NS value is only for an existing building (note d)


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def rules():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def _given(group, column, kind, stories, provisions=False):
    g = {"occupancy_group": group, "sprinklered_903_3_1_1": False, "sprinklered_903_3_1_2": False,
         "sprinklered_903_3_1_3": False, "nfpa_13r_stated": False, **COLUMN[column]}
    if kind is not None:
        g["construction_type"] = kind
    if stories is not None:
        g["stories_above_grade_plane"] = stories
    if provisions is not None:
        g["special_height_area_provisions"] = provisions
    return g


def _outcome(rule, given, ctx):
    [row] = parts.rows(rule, {"story": [{"id": "p1", "measures": {}}]}, given, ctx.allowed())
    return row["outcome"]


def _rule(rules, group):
    return rules["general.bc_table_504_4_" + group.lower().replace("-", "").replace(" ", "_")]


@pytest.mark.parametrize("group", [g for g in TABLE_504_4 if not g.startswith("I-1")])
def test_every_cell_of_table_504_4_is_its_rows_limit(group, rules, ctx):
    rule = _rule(rules, group)
    for column, cells in TABLE_504_4[group].items():
        for kind, cell in zip(TYPES, cells.split()):
            given = lambda n: _given(group, column, kind, n)
            if column == "NS" and group.startswith(NOTE_D):
                # note d; but where the S cell is NP too no column permits the type (#494's eval): a fail
                s_cell = TABLE_504_4[group]["S"].split()[TYPES.index(kind)]
                assert _outcome(rule, given(1), ctx) == ("fail" if s_cell == "NP" else "needs_review"), (column, kind)
            elif group == "R-4" and column == "S13D":    # review round 2: 13D only in R-4 Condition 1 (903.3.1.3)
                assert _outcome(rule, given(1), ctx) == "needs_review", (column, kind)
            elif cell == "UL":
                assert _outcome(rule, given(99), ctx) == "pass", (column, kind)
            elif cell == "NP":
                assert _outcome(rule, given(1), ctx) == "fail", (column, kind)
            else:
                assert _outcome(rule, given(int(cell)), ctx) == "pass", (column, kind, cell)
                assert _outcome(rule, given(int(cell) + 1), ctx) == "fail", (column, kind, cell)
                # over it, with a special provision stated or not ruled out: a person checks, never a fail
                for provisions in (True, None):
                    over = _given(group, column, kind, int(cell) + 1, provisions)
                    assert _outcome(rule, over, ctx) == "needs_review", (column, kind, provisions)


def test_group_i1_passes_within_both_conditions_and_fails_over_both(rules, ctx):
    rule = _rule(rules, "I-1")
    one, two = (TABLE_504_4[f"I-1 Condition {n}"]["S"].split() for n in (1, 2))
    for kind, a, b in zip(TYPES, one, two):
        if "UL" in (a, b):
            continue
        lo, hi = min(int(a), int(b)), max(int(a), int(b))
        assert _outcome(rule, _given("I-1", "S", kind, lo), ctx) == "pass", kind
        assert _outcome(rule, _given("I-1", "S", kind, hi + 1), ctx) == "fail", kind
        if lo < hi:
            assert _outcome(rule, _given("I-1", "S", kind, hi), ctx) == "needs_review", kind     # which condition
        for provisions in (True, None):          # review round 1: over both, a special provision not ruled out
            assert _outcome(rule, _given("I-1", "S", kind, hi + 1, provisions), ctx) == "needs_review", kind
    # note d: unsprinklered never a pass; an NFPA 13R or 13D system (no S13R or S13D row) a person's check
    assert _outcome(rule, _given("I-1", "NS", "IB", 1), ctx) == "needs_review"
    for system in ({"nfpa_13r_stated": True}, {"sprinklered_903_3_1_3": True}):
        assert _outcome(rule, {**_given("I-1", "NS", "IB", 1), **system}, ctx) == "needs_review", system


@pytest.mark.parametrize("group", ["B", "R-2", "H-3"])
def test_a_blank_type_or_count_or_sprinkler_is_never_a_pass(group, rules, ctx):
    rule = _rule(rules, group)
    assert _outcome(rule, _given(group, "S", None, 1), ctx) == "needs_review"          # no type
    assert _outcome(rule, _given(group, "S", "VB", None), ctx) == "needs_review"       # no count
    blank = _given(group, "S", "VB", 1)
    for k in ("sprinklered_903_3_1_1", "sprinklered_903_3_1_2", "sprinklered_903_3_1_3"):
        blank.pop(k)
    assert _outcome(rule, blank, ctx) == "needs_review"                                 # no sprinkler system


def test_a_13r_or_13d_system_outside_group_r_is_a_persons_check(rules, ctx):
    rule = _rule(rules, "B")
    for system in ({"nfpa_13r_stated": True}, {"sprinklered_903_3_1_3": True}):
        assert _outcome(rule, {**_given("B", "NS", "VB", 1), **system}, ctx) == "needs_review", system


def test_two_or_more_groups_are_504_2s_persons_check(rules, ctx):
    rule = rules["general.bc_504_4_mixed_stories"]
    assert rule["kind"] == "flag" and _outcome(rule, {"occupancy_group": "mixed"}, ctx) == "needs_review"
    assert _outcome(_rule(rules, "B"), _given("mixed", "S", "VB", 1), ctx) == "not_applicable"


def test_the_test_buildings_answer_as_worked_by_hand_and_never_pass_otherwise(rules, ctx):
    """The hand-worked answer key (test_data/answer_keys/table_504_4_test_buildings/hand_check.yaml): each test
    building's stated facts, with its permit set's type of construction, give its hand answer on every story row of
    the rule its group reaches (504.2's flag for two or more groups), and never a pass where the hand answer isn't."""
    import json
    from design_checker import code_scope
    key = load(REPO / "test_data/answer_keys/table_504_4_test_buildings/hand_check.yaml")["buildings"]
    assert len(key) >= 6
    for name, b in key.items():
        block = dict(json.loads((REPO / b["request"]).read_text(encoding="utf-8"))["interior"].get("building") or {})
        if b["type_stated"]:
            block["construction_type"] = b["type_stated"]
        else:                     # the key's "states none" (worked before the twelve-unit's marks stated V-A, GOD-105)
            block.pop("construction_type", None)
        block.update(b.get("extra") or {})
        given = code_scope.building_measures(block)
        group = given.get("occupancy_group")
        rule = rules["general.bc_504_4_mixed_stories"] if group == "mixed" else _rule(rules, group)
        got = _outcome(rule, given, ctx)
        assert got == b["hand"], (name, got)
        assert got != "pass" or b["hand"] == "pass", name


def test_every_text_asking_the_special_provisions_names_every_exception():
    """Review round 3: the Setup prompt, the measure's plain name, the interior format and the Revit mark name the same
    exceptions as the fact's meaning, so an architect reading any one of them never answers No for a grain elevator
    (426.1.1) or a control tower (412.2.1.1) it leaves out."""
    from design_checker import each_part, ui_data
    texts = {"ui_data": ui_data.FIELD_HEADLINES["building.special_height_area_provisions"],
             "each_part": each_part.MEASURE_NAMES["special_height_area_provisions"],
             "format": (REPO / "docs/interior/interior_description_format.md").read_text(encoding="utf-8"),
             "mark": (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")}
    for where, text in texts.items():
        for section in ("402", "406.5", "412.2.1.1", "426.1.1", "503.1.1", "504.1", "507", "510", "Appendix C"):
            assert section in text, (where, section)


def test_section_504_4_is_checked_not_listed_not_checked_yet():
    """Review round 4: section 504.4 itself ("shall not exceed the limits specified in Table 504.4") has a rule named
    for it (504.2's flag applied to the stories, quoting 504.4), so the check's "not checked yet" line never names it."""
    report = load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/6_coverage_report/"
                         "gov.ny.building.2025.rules.yaml")
    left = report["not_checked_yet"]
    names = set(left) if isinstance(left, (list, dict)) else set()
    assert "504.4" not in names and "Table 504.4" not in names


def test_the_boundary_cells_the_page_was_read_by(rules, ctx):
    """#493's live-eval to-do: Table 504.4 prints R-2's NS and S13R labels across rows, so its boundary cells are
    pinned: R-2 with an NFPA 13R system counted, Type VB 3 stories and Type VA 4 (p.139)."""
    rule = rules["general.bc_table_504_4_r2"]
    assert _outcome(rule, _given("R-2", "S13R", "VB", 3), ctx) == "pass"
    assert _outcome(rule, _given("R-2", "S13R", "VB", 4), ctx) == "fail"
    assert _outcome(rule, _given("R-2", "S13R", "VA", 4), ctx) == "pass"
    assert _outcome(rule, _given("R-2", "S13R", "VA", 5), ctx) == "fail"


@pytest.mark.parametrize("group", [g for g in TABLE_504_4 if not g.startswith("I-1")] + ["I-1"])
def test_more_than_one_type_is_never_one_types_cell(group, rules, ctx):
    """#493's live-eval to-do: a building of more than one type (503.1's portions separated by fire walls) is a
    person's check on every rule reading the type, whatever its stories or sprinkler system: never a pass, never a
    fail (one type's cell for the whole building)."""
    rule = _rule(rules, group)
    for column in ("S", "S13R", "S13D", "NS"):
        for stories in (1, 3, 30):
            for provisions in (False, True, None):
                assert _outcome(rule, _given(group, column, "mixed", stories, provisions), ctx) == "needs_review", \
                    (column, stories, provisions)


def _rank(cell):
    return float("inf") if cell == "UL" else (-1 if cell == "NP" else int(cell))


def _s_cells(group):
    """The row's S cells by type; Group I-1's the larger of its two conditions' (Condition 1's everywhere)."""
    if group == "I-1":
        one, two = (TABLE_504_4[f"I-1 Condition {n}"]["S"].split() for n in (1, 2))
        return [max(a, b, key=_rank) for a, b in zip(one, two)]
    return TABLE_504_4[group]["S"].split()


def test_the_s_column_is_never_below_another_column():
    """#494's eval (F1) rests on it: for every row and type, S is at least NS, S13R and S13D (UL unlimited, NP below
    every number, and an NP S cell has every other column NP), so over the S cell every column is over."""
    for group, columns in TABLE_504_4.items():
        s = columns["S"].split()
        for column, cells in columns.items():
            for kind, a, b in zip(TYPES, s, cells.split()):
                assert _rank(a) >= _rank(b) and (a != "NP" or b == "NP"), (group, column, kind, a, b)


SYSTEMS = {"not sprinklered": {}, "NFPA 13R stated, not counted": {"nfpa_13r_stated": True},
           "NFPA 13D": {"sprinklered_903_3_1_3": True}}


@pytest.mark.parametrize("group", [g for g in TABLE_504_4 if not g.startswith("I-1")] + ["I-1"])
def test_over_the_s_cell_every_system_fails(group, rules, ctx):
    """#494's eval (F1): a missed fail. Over the row's S cell for the type every column is over, so a building not
    stated sprinklered as S names, or with an NFPA 13R (not counted: 903.3.1.2) or 13D system, fails there, never a
    person's check on which column applies; a special provision stated or not ruled out, no type or no count stated
    (but for an NP type), still needs review."""
    rule = _rule(rules, group)
    for kind, cell in zip(TYPES, _s_cells(group)):
        if cell == "UL":
            continue
        over = 1 if cell == "NP" else int(cell) + 1
        for name, system in SYSTEMS.items():
            given = {**_given(group, "NS", kind, over), **system}
            assert _outcome(rule, given, ctx) == "fail", (kind, name)
            for provisions in (True, None):
                assert _outcome(rule, {**_given(group, "NS", kind, over, provisions), **system}, ctx) == \
                    "needs_review", (kind, name, provisions)
            assert _outcome(rule, {**_given(group, "NS", None, over), **system}, ctx) == "needs_review", (kind, name)
            # no count: a person's check, but an NP type (every column NP) fails whatever the count
            assert _outcome(rule, {**_given(group, "NS", kind, None), **system}, ctx) == \
                ("fail" if cell == "NP" else "needs_review"), (kind, name)


def _r2_13r(stories, kind="VA", provisions=False, heights_within=True):
    """An R-2 building block with an NFPA 13R system, as the architect states it, read as the checker reads it."""
    from design_checker import code_scope
    block = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r", "nfpa_13r_heights_within": heights_within,
             "stories_above_grade_plane": stories}
    if kind is not None:
        block["construction_type"] = kind
    if provisions is not None:
        block["special_height_area_provisions"] = provisions
    return code_scope.building_measures(block)


def test_an_r2_with_13r_over_four_stories_fails_over_every_cell(rules, ctx):
    """#494's eval (F1), worked: R-2, NFPA 13R stated, heights within, Type VA, 5 stories, special provisions No: 13R
    isn't S13R over four stories (903.3.1.2), and 5 is over every VA cell (S 4, S13R 4, NS 3): a fail, where it was a
    needs review for being unsprinklered."""
    rule = rules["general.bc_table_504_4_r2"]
    assert _r2_13r(5)["sprinklered_903_3_1_2"] is False
    assert _outcome(rule, _r2_13r(5), ctx) == "fail"
    assert _outcome(rule, _r2_13r(4), ctx) == "pass"                     # S13R VA: 4
    assert _outcome(rule, _r2_13r(4, "VB"), ctx) == "fail"               # S13R VB: 3
    assert _outcome(rule, _r2_13r(5, None), ctx) == "needs_review"       # type blank
    assert _outcome(rule, _r2_13r(5, provisions=None), ctx) == "needs_review"   # special provisions blank
    assert _outcome(rule, _r2_13r(5, "mixed"), ctx) == "needs_review"    # more than one type
    assert _outcome(rule, _r2_13r(None), ctx) == "needs_review"          # no count


def test_a_13r_not_counted_within_the_s_cell_says_why_first(rules, ctx):
    """#494's eval (F1): within the S cell (R-2 Type IIIA, S 5), a stated NFPA 13R that 903.3.1.2 doesn't count
    (5 stories) is a person's check, and the first reason says why the system isn't S13R."""
    from rule_format.rulebook import _condition, _kinds
    rule = rules["general.bc_table_504_4_r2"]
    given = _r2_13r(5, "IIIA")
    assert _outcome(rule, given, ctx) == "needs_review"
    kinds = _kinds(ctx.allowed())
    held = [r["reason"] for r in rule["review_when"] if _condition(r["when"], given, kinds)]
    assert held[0].startswith("NFPA 13R stated, but 903.3.1.2 permits it only in Group R buildings of four stories"), \
        held
    assert held[1].startswith("No sprinkler system the row's S or S13R columns name (stated: none, NFPA 13D, or an "
                              "NFPA 13R that 903.3.1.2 doesn't count): a new Group R-2 building is required to be "
                              "sprinklered (903.2.8, note h)"), held


@pytest.mark.parametrize("group, words", [
    ("R-2", "No sprinkler system the row's S or S13R columns name (stated: none, NFPA 13D, or an NFPA 13R that "
            "903.3.1.2 doesn't count): a new Group R-2 building is required to be sprinklered (903.2.8, note h)"),
    ("R-4", "No sprinkler system the row's S, S13R or S13D columns name (stated: none, or an NFPA 13R that 903.3.1.2 "
            "doesn't count): a new Group R-4 building is required to be sprinklered (903.2.8, note h)"),
    ("H-3", "No sprinkler system the row's S column names (stated: none, or an NFPA 13R or 13D system): a new Group "
            "H-3 building is required to be sprinklered (903.2, the row's notes)")])
def test_the_unsprinklered_review_leads_with_its_point(group, words, rules, ctx):
    """#494's eval (B): the review fires where a system was stated that the row's columns don't name (none, 13D, a
    13R not counted), so its reason says that first, never "Not stated sprinklered throughout" (clipped in the pane
    before its point)."""
    from rule_format.rulebook import _condition, _kinds
    rule = _rule(rules, group)
    given = _given(group, "NS", "IIIA", 1)
    held = [r["reason"] for r in rule["review_when"] if _condition(r["when"], given, _kinds(ctx.allowed()))]
    assert held and held[0].startswith(words), held
    assert held[0].endswith("the NS value is only for evaluating an existing building's height under the Existing "
                            "Building Code (note d): a person checks."), held[0]


def _line(group, values, rules, ctx):
    from design_checker import each_part
    rule = _rule(rules, group)
    [row] = parts.rows(rule, {"story": [{"id": "p1", "name": "Level 1", "measures": {}}]}, values, ctx.allowed())
    return row["outcome"], each_part.line(row, rule, values, ctx.allowed())


def test_a_fail_line_names_the_stories_limit(rules, ctx):
    """#494's eval (A): a fail says the count and the limit, never the title alone: the stated column's cell where the
    stated system settles it, else the most stories that aren't a fail (never a stricter limit than the building is
    held to); an NP type says it isn't permitted."""
    stories = "stories above grade plane (the building's, as the architect counts them)"
    counted = {**_given("R-2", "S13R", "VB", 4), "nfpa_13r_stated": True}
    assert _line("R-2", counted, rules, ctx) == ("fail", f"Level 1: {stories} 4, needs ≤ 3")
    not_counted = {**_given("R-2", "NS", "VA", 5), "nfpa_13r_stated": True}           # over every VA cell
    assert _line("R-2", not_counted, rules, ctx) == ("fail", f"Level 1: {stories} 5, needs ≤ 4")
    assert _line("R-2", _given("R-2", "S", "IB", 13), rules, ctx) == ("fail", f"Level 1: {stories} 13, needs ≤ 12")
    assert _line("A-1", _given("A-1", "NS", "VB", 2), rules, ctx) == ("fail", f"Level 1: {stories} 2, needs ≤ 1")
    # A-1 with 13R (no S13R column): 2 stories is a person's check (which column), so 3 needs ≤ 2, never NS's 1
    assert _line("A-1", {**_given("A-1", "NS", "VB", 3), "nfpa_13r_stated": True}, rules, ctx) == \
        ("fail", f"Level 1: {stories} 3, needs ≤ 2")
    # I-1: 3 stories (Condition 1's VB) is a person's check, 4 fails: needs ≤ 3, never Condition 2's 2
    assert _line("I-1", _given("I-1", "S", "VB", 4), rules, ctx) == ("fail", f"Level 1: {stories} 4, needs ≤ 3")
    assert _line("H-1", _given("H-1", "S", "VB", 2), rules, ctx) == \
        ("fail", "Level 1: Type of construction VB: not permitted (NP) in Group H-1")


@pytest.mark.parametrize("group, kind", [("H-1", "VB"), ("I-2", "IIIB"), ("I-2", "VB")])
def test_an_np_cells_fail_says_not_permitted(group, kind, rules, ctx):
    """#494's eval: a fail on an NP cell says the type isn't permitted, never another type's count ("needs ≤ 1")."""
    from design_checker import each_part
    rule = _rule(rules, group)
    for stories in (1, 2):
        values = _given(group, "S", kind, stories)
        [row] = parts.rows(rule, {"story": [{"id": "p1", "name": "Level 1", "measures": {}}]}, values, ctx.allowed())
        assert row["outcome"] == "fail"
        text = each_part.line(row, rule, values, ctx.allowed())
        assert text == f"Level 1: Type of construction {kind}: not permitted (NP) in Group {group}", text
    # a numbered cell's fail still says its count
    values = _given("H-1", "S", "VA", 2)
    rule = _rule(rules, "H-1")
    [row] = parts.rows(rule, {"story": [{"id": "p1", "name": "Level 1", "measures": {}}]}, values, ctx.allowed())
    assert "not permitted" not in each_part.line(row, rule, values, ctx.allowed())


def test_a_huge_stated_count_fails_quickly_with_its_limit(rules, ctx):
    """Review round 1 of #494's eval fixes: the fail line's limit is found from the check's largest number down, never
    from the stated count (a typed 10,000,000 stories once walked every count below it)."""
    import time
    stories = "stories above grade plane (the building's, as the architect counts them)"
    start = time.perf_counter()
    got = _line("R-2", _given("R-2", "S", "VB", 10 ** 7), rules, ctx)
    assert got == ("fail", f"Level 1: {stories} 10000000, needs ≤ 3")
    assert time.perf_counter() - start < 5


def test_a_worked_out_limit_is_never_said_as_a_written_number_s_bound(rules, ctx):
    """Review round 2: the walk's cap holds only where every limit of the count is a number written out (or an if/else
    of them); a limit worked out (2 * 3) never gives a wrong, stricter "needs ≤ 4": the true 6, or the title."""
    rule = {**_rule(rules, "R-2"), "review_when": [],
            "check": '(sprinklered_903_3_1_1 and construction_type in ["VB"] '
                     'and stories_above_grade_plane <= 2 * 3) or (not sprinklered_903_3_1_1 '
                     'and construction_type in ["VB"] and stories_above_grade_plane <= 2 * 2)'}
    from design_checker import each_part
    values = _given("R-2", "S", "VB", 8)
    [row] = parts.rows(rule, {"story": [{"id": "p1", "name": "Level 1", "measures": {}}]}, values, ctx.allowed())
    assert row["outcome"] == "fail"
    text = each_part.line(row, rule, values, ctx.allowed())
    assert "needs ≤ 4" not in text and (text.endswith("needs ≤ 6") or text == f"Level 1: {rule['title']}"), text


@pytest.mark.parametrize("check, review", [
    ('stories_above_grade_plane <= 3) or (not sprinklered_903_3_1_1 and construction_type in ["VB"] '
     'and stories_above_grade_plane / 2 <= 3', None),
    ('stories_above_grade_plane <= 3) or (not sprinklered_903_3_1_1 and construction_type in ["VB"] '
     'and stories_above_grade_plane - 3 <= 2', None),
    ('stories_above_grade_plane <= 3) or (not sprinklered_903_3_1_1 and construction_type in ["VB"] '
     'and stories_above_grade_plane <= 2', "stories_above_grade_plane * 0.5 <= 3"),
])
def test_a_count_inside_arithmetic_is_never_said_as_a_written_number_s_bound(rules, ctx, check, review):
    """Review round 3: the count inside arithmetic (stories / 2 <= 3, stories - 3 <= 2, or in a review) has no bound in
    the numbers written, so the line says the title, never the wrong, stricter "needs ≤ 4"."""
    rule = {**_rule(rules, "R-2"), "check": f'(sprinklered_903_3_1_1 and construction_type in ["VB"] and {check})',
            "review_when": [] if review is None else [{"when": review, "reason": "a test's review"}]}
    from design_checker import each_part
    values = _given("R-2", "NS", "VB", 30)
    [row] = parts.rows(rule, {"story": [{"id": "p1", "name": "Level 1", "measures": {}}]}, values, ctx.allowed())
    assert row["outcome"] == "fail", row
    text = each_part.line(row, rule, values, ctx.allowed())
    assert "needs ≤ 4" not in text and text == f"Level 1: {rule['title']}", text


# Table 506.2 (pp.141-143), typed from the page images: every full row agrees with the second reading's transcript (65)
TABLE_506_2 = {
    "A-1": {"NS": "UL UL 15500 8500 14000 8500 45000 30000 18750 15000 11500 5500", "S1": "UL UL 62000 34000 56000 34000 180000 120000 75000 60000 46000 22000", "SM": "UL UL 46500 25500 42000 25500 135000 90000 56250 45000 34500 16500"},
    "A-2": {"NS": "UL UL 15500 9500 14000 9500 45000 30000 18750 15000 11500 6000", "S1": "UL UL 62000 38000 56000 38000 180000 120000 75000 60000 46000 24000", "SM": "UL UL 46500 28500 42000 28500 135000 90000 56250 45000 34500 18000"},
    "A-3": {"NS": "UL UL 15500 9500 14000 9500 45000 30000 18750 15000 11500 6000", "S1": "UL UL 62000 38000 56000 38000 180000 120000 75000 60000 46000 24000", "SM": "UL UL 46500 28500 42000 28500 135000 90000 56250 45000 34500 18000"},
    "A-4": {"NS": "UL UL 15500 9500 14000 9500 45000 30000 18750 15000 11500 6000", "S1": "UL UL 62000 38000 56000 38000 180000 120000 75000 60000 46000 24000", "SM": "UL UL 46500 28500 42000 28500 135000 90000 56250 45000 34500 18000"},
    "A-5": {"NS": "UL UL UL UL UL UL UL UL UL UL UL UL", "S1": "UL UL UL UL UL UL UL UL UL UL UL UL", "SM": "UL UL UL UL UL UL UL UL UL UL UL UL"},
    "B": {"NS": "UL UL 37500 23000 28500 19000 108000 72000 45000 36000 18000 9000", "S1": "UL UL 150000 92000 114000 76000 432000 288000 180000 144000 72000 36000", "SM": "UL UL 112500 69000 85500 57000 324000 216000 135000 108000 54000 27000"},
    "E": {"NS": "UL UL 26500 14500 23500 14500 76500 51000 31875 25500 18500 9500", "S1": "UL UL 106000 58000 94000 58000 306000 204000 127500 102000 74000 38000", "SM": "UL UL 79500 43500 70500 43500 229500 153000 95625 76500 55500 28500"},
    "F-1": {"NS": "UL UL 25000 15500 19000 12000 100500 67000 41875 33500 14000 8500", "S1": "UL UL 100000 62000 76000 48000 402000 268000 167500 134000 56000 34000", "SM": "UL UL 75000 46500 57000 36000 301500 201000 125625 100500 42000 25500"},
    "F-2": {"NS": "UL UL 37500 23000 28500 18000 151500 101000 63125 50500 21000 13000", "S1": "UL UL 150000 92000 114000 72000 606000 404000 252500 202000 84000 52000", "SM": "UL UL 112500 69000 85500 54000 454500 303000 189375 151500 63000 39000"},
    "H-1": {"NS": "21000 16500 11000 7000 9500 7000 10500 10500 10500 10500 7500 NP", "S1": "21000 16500 11000 7000 9500 7000 10500 10500 10500 10500 7500 NP"},
    "H-2": {"NS": "21000 16500 11000 7000 9500 7000 10500 10500 10500 10500 7500 3000", "S1": "21000 16500 11000 7000 9500 7000 10500 10500 10500 10500 7500 3000", "SM": "21000 16500 11000 7000 9500 7000 10500 10500 10500 10500 7500 3000"},
    "H-3": {"NS": "UL 60000 26500 14000 17500 13000 25500 25500 25500 25500 10000 5000", "S1": "UL 60000 26500 14000 17500 13000 25500 25500 25500 25500 10000 5000", "SM": "UL 60000 26500 14000 17500 13000 25500 25500 25500 25500 10000 5000"},
    "H-4": {"NS": "UL UL 37500 17500 28500 17500 72000 54000 40500 36000 18000 6500", "S1": "UL UL 150000 70000 114000 70000 288000 216000 162000 144000 72000 26000", "SM": "UL UL 112500 52500 85500 52500 216000 162000 121500 108000 54000 19500"},
    "H-5": {"NS": "UL UL 37500 23000 28500 19000 72000 54000 40500 36000 18000 9000", "S1": "UL UL 150000 92000 114000 76000 288000 216000 162000 144000 72000 36000", "SM": "UL UL 112500 69000 85500 57000 216000 162000 121500 108000 54000 27000"},
    "I-1": {"NS": "UL 55000 19000 10000 16500 10000 54000 36000 18000 18000 10500 4500", "S1": "UL 220000 76000 40000 66000 40000 216000 144000 72000 72000 42000 18000", "SM": "UL 165000 57000 30000 49500 30000 162000 108000 54000 54000 31500 13500"},
    "I-2": {"NS": "UL UL 15000 11000 12000 NP 36000 24000 12000 12000 9500 NP", "S1": "UL UL 60000 44000 48000 NP 144000 96000 48000 48000 38000 NP", "SM": "UL UL 45000 33000 36000 NP 108000 72000 36000 36000 28500 NP"},
    "I-3": {"NS": "UL UL 15000 10000 10500 7500 36000 24000 12000 12000 7500 5000", "S1": "UL UL 60000 40000 42000 30000 144000 96000 48000 48000 30000 20000", "SM": "UL UL 45000 30000 31500 22500 108000 72000 36000 36000 22500 15000"},
    "I-4": {"NS": "UL 60500 26500 13000 23500 13000 76500 51000 25500 25500 18500 9000", "S1": "UL 121000 106000 52000 94000 52000 306000 204000 102000 102000 74000 36000", "SM": "UL 181500 79500 39000 70500 39000 229500 153000 76500 76500 55500 27000"},
    "M": {"NS": "UL UL 21500 12500 18500 12500 61500 41000 26625 20500 14000 9000", "S1": "UL UL 86000 50000 74000 50000 246000 164000 102500 82000 56000 36000", "SM": "UL UL 64500 37500 55500 37500 184500 123000 76875 61500 42000 27000"},
    "R-1": {"NS": "UL UL 24000 16000 24000 16000 61500 41000 25625 20500 12000 7000", "S13R": "UL UL 24000 16000 24000 16000 61500 41000 25625 20500 12000 7000", "S1": "UL UL 96000 64000 96000 64000 246000 164000 102500 82000 48000 28000", "SM": "UL UL 72000 48000 72000 48000 184500 123000 76875 61500 36000 21000"},
    "R-2": {"NS": "UL UL 24000 16000 24000 16000 61500 41000 25625 20500 12000 7000", "S13R": "UL UL 24000 16000 24000 16000 61500 41000 25625 20500 12000 7000", "S1": "UL UL 96000 64000 96000 64000 246000 164000 102500 82000 48000 28000", "SM": "UL UL 72000 48000 72000 48000 184500 123000 76875 61500 36000 21000"},
    "R-3": {"NS": "UL UL UL UL UL UL UL UL UL UL UL UL", "S13D": "UL UL UL UL UL UL UL UL UL UL UL UL", "S13R": "UL UL UL UL UL UL UL UL UL UL UL UL", "S1": "UL UL UL UL UL UL UL UL UL UL UL UL", "SM": "UL UL UL UL UL UL UL UL UL UL UL UL"},
    "R-4": {"NS": "UL UL 24000 16000 24000 16000 61500 41000 25625 20500 12000 7000", "S13R": "UL UL 24000 16000 24000 16000 61500 41000 25625 20500 12000 7000", "S1": "UL UL 96000 64000 96000 64000 246000 164000 102500 82000 48000 28000", "SM": "UL UL 72000 48000 72000 48000 184500 123000 76875 61500 36000 21000", "S13D": "UL UL 24000 16000 24000 16000 61500 41000 25625 20500 12000 7000"},
    "S-1": {"NS": "UL 48000 26000 17500 26000 17500 76500 51000 31875 25500 14000 9000", "S1": "UL 192000 104000 70000 104000 70000 306000 204000 127500 102000 56000 36000", "SM": "UL 144000 78000 52500 78000 52500 229500 153000 95625 76500 42000 27000"},
    "S-2": {"NS": "UL 79000 39000 26000 39000 26000 115500 77000 48125 38500 21000 13500", "S1": "UL 316000 156000 104000 156000 104000 462000 308000 192500 154000 84000 54000", "SM": "UL 237000 117000 78000 117000 78000 346500 231000 144375 115500 63000 40500"},
    "U": {"NS": "UL 35500 19000 8500 14000 8500 54000 36000 22500 18000 9000 5500", "S1": "UL 142000 76000 34000 56000 34000 216000 144000 90000 72000 36000 22000", "SM": "UL 106500 57000 25500 42000 25500 162000 108000 67500 54000 27000 16500"},
}
COLUMN_506 = {"S1": ({"sprinklered_903_3_1_1": True}, 1), "SM": ({"sprinklered_903_3_1_1": True}, 2),
              "S13R": ({"sprinklered_903_3_1_2": True}, 1), "S13D": ({"sprinklered_903_3_1_3": True}, 1), "NS": ({}, 3)}   # NS: any story count (the NS rule reads none)


def _area_rule(rules, group, column):
    return rules[f"general.bc_table_506_2_{group.lower().replace('-', '')}_{column.lower()}"]


def _area(rule, group, column, kind, area, ctx, provisions=False, unwalled=False):
    flags, stories = COLUMN_506[column]
    given = {**_given(group, "NS", kind, stories, provisions), **flags}
    if unwalled is not None:
        given["unwalled_covered_areas"] = unwalled
    [row] = parts.rows(rule, {"story": [{"id": "p1", "measures": {"story_building_area": area}}]}, given, ctx.allowed())
    return row["outcome"]


@pytest.mark.parametrize("group", sorted(TABLE_506_2))
def test_every_cell_of_table_506_2_is_its_rows_area_per_story(group, rules, ctx):
    """Equation 5-1 (506.2.1): A_a = A_t + NS × I_f. The frontage increase isn't measured, so at most A_t passes, over
    A_t + 0.75 × NS (Table 506.3.3's most) fails with no special provision stated, and between is a person's check."""
    cols = TABLE_506_2[group]
    for column, cells in cols.items():
        if all(c == "UL" for c in cells.split()) or (column == "NS" and group.startswith(NOTE_D)) or \
                (group == "R-4" and column == "S13D"):          # 13D in R-4 Condition 1 only: the flag's
            assert f"general.bc_table_506_2_{group.lower().replace('-', '')}_{column.lower()}" not in rules
            continue
        rule = _area_rule(rules, group, column)
        for kind, cell, ns, s1 in zip(TYPES, cells.split(), cols["NS"].split(),
                                      (cols.get("S1") or cells).split()):
            if cell == "UL":
                assert _area(rule, group, column, kind, 10 ** 7, ctx) == "pass", (column, kind)
            elif cell == "NP":
                assert _area(rule, group, column, kind, 100, ctx) == "fail", (column, kind)
            else:
                at, most = int(cell), int(cell) + 0.75 * int(ns)
                assert _area(rule, group, column, kind, at, ctx) == "pass", (column, kind)
                assert _area(rule, group, column, kind, at + 1, ctx) == "needs_review", (column, kind)   # frontage
                assert _area(rule, group, column, kind, most, ctx) == "needs_review", (column, kind)
                # review round 1: 202 AREA, BUILDING counts covered areas without walls: Yes or blank, never a pass
                for unwalled in (True, None):
                    assert _area(rule, group, column, kind, at, ctx, unwalled=unwalled) == "needs_review"
                # review round 1: a basement is held to the one-story area (506.1.3), so SM's fail starts past S1's
                over = max(most, int(s1) + 0.75 * int(ns)) if column == "SM" else most
                if over > most:
                    assert _area(rule, group, column, kind, over, ctx) == "needs_review", (column, kind)
                assert _area(rule, group, column, kind, over + 1, ctx) == "fail", (column, kind)
                for provisions in (True, None):
                    assert _area(rule, group, column, kind, over + 1, ctx, provisions) == "needs_review"


def test_one_story_reads_s1_and_two_or_more_sm_and_unknown_stories_never_pass(rules, ctx):
    s1, sm = _area_rule(rules, "B", "S1"), _area_rule(rules, "B", "SM")
    given = {**_given("B", "S", "VB", 1), "stories_above_grade_plane": 1, "unwalled_covered_areas": False}
    story = lambda a: {"story": [{"id": "p1", "measures": {"story_building_area": a}}]}
    assert parts.rows(s1, story(36000), given, ctx.allowed())[0]["outcome"] == "pass"
    assert parts.rows(sm, story(36000), given, ctx.allowed())[0]["outcome"] == "not_applicable"
    given["stories_above_grade_plane"] = 2
    assert parts.rows(sm, story(27000), given, ctx.allowed())[0]["outcome"] == "pass"
    assert parts.rows(s1, story(27000), given, ctx.allowed())[0]["outcome"] == "not_applicable"
    given.pop("stories_above_grade_plane")
    for rule in (s1, sm):
        assert parts.rows(rule, story(1000), given, ctx.allowed())[0]["outcome"] == "needs_review"


def test_an_unsprinklered_group_h_i_or_r_area_is_never_a_pass(rules, ctx):
    flag = rules["general.bc_506_2_note_d_not_sprinklered"]
    assert flag["kind"] == "flag"
    for group in ("H-2", "I-3", "R-2"):
        assert _outcome(flag, _given(group, "NS", "VB", 1), ctx) == "needs_review", group
    assert _outcome(flag, _given("R-4", "S13D", "VB", 1), ctx) == "needs_review"        # 903.3.1.3: Condition 1 only
    assert _outcome(flag, _given("R-3", "S13D", "VB", 1), ctx) == "not_applicable"
    for group in ("H-2", "I-3", "R-1", "R-2"):          # 903.3.1.3 permits 13D in R-3 and R-4 Condition 1 alone: the
        assert _outcome(flag, _given(group, "S13D", "VB", 1), ctx) == "needs_review", group      # flag, never silence
    assert _outcome(flag, _given("B", "NS", "VB", 1), ctx) == "not_applicable"


@pytest.fixture(scope="module")
def measured_routes():
    """Each test building's routes, measured once for the module (the checker's own measuring, the story areas the
    Table 506.2 rules read: measuring is most of a check's time)."""
    import copy
    import json
    from design_checker import egress
    from model_measurement.routes.story_place import ground_of
    held = {}

    def routes(path):
        if path not in held:
            request = json.loads((REPO / path).read_text(encoding="utf-8"))
            held[path] = egress.measure_routes(request["interior"], ground=ground_of(request["facts"]))
        return copy.deepcopy(held[path])
    return routes


def test_the_test_buildings_areas_answer_as_worked_by_hand(rules, ctx, measured_routes):
    """The hand-worked area key (test_data/answer_keys/table_506_2_test_buildings/hand_check.yaml): the rule the key
    names, on each test building's own measured story areas (its routes, as the checker measures them) and its building
    facts as the checker works them out (code_scope.building_measures, with its permit set's type of construction),
    gives the hand answer on every story row, and never a pass where the hand answer isn't. (Was the whole checker on
    each request, 4 answers: ~10 min on CI; the routes measured once instead: review of the test's time.)"""
    import json
    from design_checker import code_scope
    key = load(REPO / "test_data/answer_keys/table_506_2_test_buildings/hand_check.yaml")["buildings"]
    assert len(key) >= 4
    for name, b in key.items():
        request = json.loads((REPO / b["request"]).read_text(encoding="utf-8"))
        block = dict(request["interior"].get("building") or {})
        if b["type_stated"]:
            block["construction_type"] = b["type_stated"]
        else:                     # the key's "no type of construction stated ... nor whether it has covered areas
            block.pop("construction_type", None)          # without walls" (worked before the twelve-unit's marks
            block.pop("unwalled_covered_areas", None)     # stated both, GOD-105)
        block.update(b.get("extra") or {})
        values = code_scope.building_measures(block, request["interior"])
        rows = parts.rows(rules[b["rule"]], measured_routes(b["request"])["parts"], values, ctx.allowed())
        got = {r["outcome"] for r in rows}
        assert rows and got == {b["hand"]}, (name, got)


def test_section_506_2_is_checked_not_listed_not_checked_yet():
    """Section 506.2 and its Table have rules named for them (the note-d flag quotes 506.2), so the check's "not
    checked yet" line names neither (review round 4 of part 1's lesson)."""
    report = load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/6_coverage_report/"
                         "gov.ny.building.2025.rules.yaml")
    left = set(report["not_checked_yet"])
    assert not left & {"506.2", "Table 506.2", "506.2.1", "506.2.2"}


def test_more_than_one_type_is_never_one_types_area(rules, ctx):
    """A building of more than one type (503.1's portions separated by fire walls) is a person's check on every
    Table 506.2 rule, whatever its area: never one type's cell for the whole building."""
    for rid, rule in rules.items():
        if not rid.startswith("general.bc_table_506_2_"):
            continue
        group = next(g for g in TABLE_506_2 if rid.startswith(f"general.bc_table_506_2_{g.lower().replace('-', '')}_"))
        column = rid.rsplit("_", 1)[1].upper()
        for area in (100, 10 ** 7):
            for provisions in (False, True, None):
                assert _area(rule, group, column, "mixed", area, ctx, provisions) == "needs_review", (rid, area)


def test_group_u_over_the_table_may_be_note_is_or_appendix_cs_a_special_provision(rules, ctx):
    """Review round 3: note i lets a one-story unsprinklered Group U greenhouse have 9,000 sq ft, or the area comply
    with Appendix C's Table C102.1 (agricultural buildings up to 12 stories by type), which Gordium doesn't check: it is
    one of the special provisions, so over the table it fails only where the architect states none applies."""
    rule = _area_rule(rules, "U", "NS")
    for stories in (1, 2, 3, 4, None):
        for provisions, want in ((None, "needs_review"), (True, "needs_review"), (False, "fail")):
            given = {**_given("U", "NS", "IIIA", stories, provisions), "unwalled_covered_areas": False}
            [row] = parts.rows(rule, {"story": [{"id": "p1", "measures": {"story_building_area": 25000}}]}, given,
                               ctx.allowed())
            assert row["outcome"] == want, (stories, provisions)


def test_a_13r_or_13d_system_outside_group_r_is_a_check_only_within_the_sprinklered_area(rules, ctx):
    """As #494's stories: the NS rule's review for a stated NFPA 13R or 13D system holds only within the row's
    sprinklered most (S1 with the most frontage), so over it every system fails (Group B, Type VB: S1 36,000, NS
    9,000: 36,000 + 6,750 = 42,750)."""
    rule = _area_rule(rules, "B", "NS")
    for system in ({"sprinklered_903_3_1_3": True}, {"nfpa_13r_stated": True}):
        given = {**_given("B", "NS", "VB", 3), **system, "unwalled_covered_areas": False}
        story = lambda a: {"story": [{"id": "p1", "measures": {"story_building_area": a}}]}
        assert parts.rows(rule, story(42750), given, ctx.allowed())[0]["outcome"] == "needs_review", system
        assert parts.rows(rule, story(42751), given, ctx.allowed())[0]["outcome"] == "fail", system


# Table 504.3 (p.137), typed from the page image: a cell spanning the NS and S rows (H-1, H-2, H-3, H-5 whole; I-1
# Condition 2 and I-2 from IIB on) is the same number in both
TABLE_504_3 = {
    "A, B, E, F, M, S, U": {"NS": "UL 160 65 55 65 55 65 65 65 65 50 40", "S": "UL 180 85 75 85 75 270 180 85 85 70 60"},
    "H-1, H-2, H-3, H-5": {"NS": "UL 160 65 55 65 55 120 90 65 65 50 40", "S": "UL 160 65 55 65 55 120 90 65 65 50 40"},
    "H-4": {"NS": "UL 160 65 55 65 55 65 65 65 65 50 40", "S": "UL 180 85 75 85 75 140 100 85 85 70 60"},
    "I-1 Condition 1, I-3": {"NS": "UL 160 65 55 65 55 65 65 65 65 50 40", "S": "UL 180 85 75 85 75 180 120 85 85 70 60"},
    "I-1 Condition 2, I-2": {"NS": "UL 160 65 55 65 55 65 65 65 65 50 40", "S": "UL 180 85 55 65 55 65 65 65 65 50 40"},
    "I-4": {"NS": "UL 160 65 55 65 55 65 65 65 65 50 40", "S": "UL 180 85 75 85 75 180 120 85 85 70 60"},
    "R": {"NS": "UL 160 65 55 65 55 65 65 65 65 50 40", "S13D": "60 60 60 60 60 60 60 60 60 60 50 40",
          "S13R": "60 60 60 60 60 60 60 60 60 60 60 60", "S": "UL 180 85 75 85 75 270 180 85 85 70 60"},
}
HEIGHT_RULES = {"A, B, E, F, M, S, U": ("a_b_e_f_m_s_u", ["A-1", "A-2", "A-3", "A-4", "A-5", "B", "E", "F-1", "F-2", "M",
                                                         "S-1", "S-2", "U"]),
                "H-1, H-2, H-3, H-5": ("h1_h2_h3_h5", ["H-1", "H-2", "H-3", "H-5"]), "H-4": ("h4", ["H-4"]),
                "I-1 Condition 1, I-3": ("i3", ["I-3"]), "I-1 Condition 2, I-2": ("i2", ["I-2"]), "I-4": ("i4", ["I-4"]),
                "R": ("r", ["R-1", "R-2", "R-3", "R-4"])}


def _height(rule, group, column, kind, most, least, ctx, provisions=False):
    given = _given(group, column, kind, None, provisions)
    for name, value in (("building_height_most_ft", most), ("building_height_least_ft", least)):
        if value is not None:
            given[name] = value
    return _outcome(rule, given, ctx)


def _cells(row, column):
    return [None if c == "UL" else int(c) for c in TABLE_504_3[row][column].split()]


@pytest.mark.parametrize("row", sorted(TABLE_504_3))
def test_every_cell_of_table_504_3_is_its_rows_height(row, rules, ctx):
    """Each cell, for each group the row names: at most the cell (the most the model shows) passes; the least over it
    fails with no special provision stated; between, or Yes or blank, is a person's check. UL passes any height."""
    slug, groups = HEIGHT_RULES[row]
    for column in TABLE_504_3[row]:
        if column == "NS" and row != "A, B, E, F, M, S, U":
            assert f"general.bc_table_504_3_{slug}_ns" not in rules            # note d: the flag's
            continue
        rule = rules[f"general.bc_table_504_3_{slug}_{column.lower()}"]
        for group in (["R-3"] if column == "S13D" else groups):
            for kind, cell in zip(TYPES, _cells(row, column)):
                if cell is None:
                    assert _height(rule, group, column, kind, 2000, 1500, ctx) == "pass", (group, column, kind)
                    continue
                assert _height(rule, group, column, kind, cell, cell - 20, ctx) == "pass", (group, column, kind)
                assert _height(rule, group, column, kind, cell + 0.01, cell - 20, ctx) == "needs_review"
                assert _height(rule, group, column, kind, cell + 30, cell, ctx) == "needs_review"
                assert _height(rule, group, column, kind, cell + 30, cell + 0.01, ctx) == "fail", (group, column, kind)
                for provisions in (True, None):
                    assert _height(rule, group, column, kind, cell + 30, cell + 1, ctx, provisions) == "needs_review"
                assert _height(rule, group, column, kind, None, cell + 1, ctx) == "needs_review"   # the most unknown
                assert _height(rule, group, column, kind, cell, None, ctx) in ("pass", "needs_review")
                assert _height(rule, group, column, "mixed", 1, 0, ctx) == "needs_review"
                assert _height(rule, group, column, None, 1, 0, ctx) == "needs_review"


def test_group_i1_passes_within_both_conditions_rows_only(rules, ctx):
    rule = rules["general.bc_table_504_3_i1_s"]
    for kind, c1, c2 in zip(TYPES, _cells("I-1 Condition 1, I-3", "S"), _cells("I-1 Condition 2, I-2", "S")):
        if c1 is None:
            assert _height(rule, "I-1", "S", kind, 2000, 1500, ctx) == "pass"
            continue
        lo, hi = min(c1, c2), max(c1, c2)
        assert _height(rule, "I-1", "S", kind, lo, lo - 20, ctx) == "pass", kind
        if hi > lo:
            assert _height(rule, "I-1", "S", kind, hi, lo + 0.5, ctx) == "needs_review", kind    # which condition
        assert _height(rule, "I-1", "S", kind, hi + 30, hi + 0.5, ctx) == "fail", kind


def test_13d_counts_only_in_group_r3_and_note_d_is_never_a_pass(rules, ctx):
    s13d = rules["general.bc_table_504_3_r_s13d"]
    for group in ("R-1", "R-2", "R-4"):
        assert _height(s13d, group, "S13D", "VB", 10, 5, ctx) == "not_applicable", group
    flag = rules["general.bc_504_3_note_d_not_sprinklered"]
    for group, column in (("R-2", "NS"), ("I-3", "NS"), ("H-2", "NS"), ("I-1", "NS"), ("R-4", "S13D"),
                          ("R-1", "S13D"), ("I-3", "S13D")):
        assert _outcome(flag, _given(group, column, "VB", None), ctx) == "needs_review", (group, column)
    for group, column in (("R-3", "S13D"), ("R-2", "S"), ("B", "NS")):
        assert _outcome(flag, _given(group, column, "VB", None), ctx) == "not_applicable", (group, column)


def _height_case(b):
    """A hand key entry's request with its facts stated as the key says."""
    import copy
    import json
    request = copy.deepcopy(json.loads((REPO / b["request"]).read_text(encoding="utf-8")))
    block = request["interior"].setdefault("building", {})
    for k in b.get("drop") or []:
        block.pop(k, None)
    block.update(b.get("building") or {})
    request["facts"].update(b.get("facts") or {})
    if b.get("grade"):                                 # the site description's own ground (finished spot grades)
        request["site"]["grade"] = b["grade"]
    return request


def test_the_test_buildings_heights_answer_as_worked_by_hand(rules, ctx):
    """The hand-worked height key (test_data/answer_keys/table_504_3_test_buildings/hand_check.yaml): the rule the key
    names, on the height the checker bounds from each Revit model's own site description and ground (check.py
    _with_height_bounds over site_json, as check_description hands them) and the facts it works out, gives the hand
    answer on every story row, never a pass where the hand answer isn't. One building also goes through the whole
    checker, so the plumbing is the checker's own. (Was the whole checker on each of 6 requests, ~15 min here: review
    of the test's time.)"""
    from design_checker import code_scope, site_json
    from design_checker.check import _with_height_bounds
    from design_checker.__main__ import answer
    from model_measurement.routes.story_place import ground_of
    key = load(REPO / "test_data/answer_keys/table_504_3_test_buildings/hand_check.yaml")["buildings"]
    assert len(key) >= 4
    want_status = {"pass": "complies", "needs_review": "needs_review", "fail": "does_not_comply"}
    for name, b in key.items():
        request = _height_case(b)
        site = site_json.to_site(request["site"])
        _, facts, _ = site_json.for_measuring(site, request["facts"])
        values = _with_height_bounds(code_scope.building_measures(request["interior"]["building"], request["interior"]),
                                     site, request["interior"], ground_of(facts))
        stories = [{"id": lv["id"], "measures": {}} for lv in request["interior"]["levels"]]
        got = {r["outcome"] for r in parts.rows(rules[b["rule"]], {"story": stories}, values, ctx.allowed())}
        assert got == {b["hand"]}, (name, got)
    whole = key["385_rhode_island_as_one_group_r3"]
    items = answer(_height_case(whole))["result"]["view"]["items"]
    assert {i["status"] for i in items if i.get("rule") == whole["rule"]} == {want_status[whole["hand"]]}


@pytest.mark.parametrize("where", ["statewide", "zoning_off"])
def test_the_height_is_measured_where_zoning_doesnt_run(where, rules):
    """The Stack B eval (P2): outside Ithaca (a New York address with no zoning rulebook) or with zoning left out in
    Setup, the checker runs the state law alone (check.py _check_state_law), and its Table 504.3 rows read the height
    bounded from the model as where zoning runs: the house on flat finished ground passes at most 32.49 ft against 40
    ft, never a person's check asking for ground and a roof the model already has."""
    from design_checker.__main__ import answer
    whole = load(REPO / "test_data/answer_keys/table_504_3_test_buildings/hand_check.yaml")["buildings"][
        "385_rhode_island_as_one_group_r3"]
    request = _height_case(whole)
    if where == "statewide":
        request["facts"] = {**{k: v for k, v in request["facts"].items() if k not in ("jurisdiction", "zone")},
                            "address": "1 Main St, Albany, NY 12207"}     # as the add-in sends an address outside Ithaca
    else:
        request["facts"]["code_books"] = ["new_york/new_york_state", "new_york/new_york_state_building",
                                          "new_york/new_york_state_existing_building"]
    result = answer(request)["result"]
    assert result["measurements"] == {}                          # zoning didn't run: the state-law path
    items = [i for i in result["view"]["items"] if i.get("rule") == whole["rule"]]
    assert items and {i["status"] for i in items} == {"complies"}, [(i["status"], i["reason"]) for i in items]
    assert all("32.49 ft" in i["reason"] for i in items), [i["reason"] for i in items]


def test_a_revit_model_with_no_ground_is_never_asked_for_flat_ground(rules):
    """Round 1 of the Stack B eval fixes (P3): Revit can't state flat ground, so a Revit request with no finished
    ground (no grade points, nothing flat) gets 504.3 rows that ask for finished spot grades placed around the building
    6 ft out, and none says "flat" (the measure's name, building_height's own reason, or story_place's words)."""
    from design_checker.__main__ import answer
    whole = load(REPO / "test_data/answer_keys/table_504_3_test_buildings/hand_check.yaml")["buildings"][
        "385_rhode_island_as_one_group_r3"]
    request = _height_case(whole)
    for k in ("ground_is_flat", "grade_elevation", "grade_points", "grade_from"):
        request["facts"].pop(k, None)
    items = [i for i in answer(request)["result"]["view"]["items"]
             if str(i.get("rule") or "").startswith("general.bc_table_504_3")]
    assert items and {i["status"] for i in items} == {"needs_review"}
    for i in items:
        said = json.dumps(i).lower()
        assert "flat" not in said, i["reason"]
    assert any("spot grades placed around the building 6 ft out" in i["reason"] for i in items)


def test_no_rule_says_tables_504_3_or_504_4_arent_checked_yet(rules):
    """The Stack B eval (P3): 508.2.2's example note still said "the height in feet (Table 504.3) isn't checked yet",
    which the architect reads; both tables are their own rules now, so no rule's words say either isn't checked."""
    import re

    def strings(x):
        if isinstance(x, str):
            yield x
        elif isinstance(x, dict):
            for v in x.values():
                yield from strings(v)
        elif isinstance(x, list):
            for v in x:
                yield from strings(v)
    for rid, rule in rules.items():
        for text in strings(rule):
            for sentence in re.split(r"[;:]|\.\s", text.replace("\u2019", "'")):
                if re.search(r"Table 504\.[34]\b", sentence):
                    assert not re.search(r"(isn't|not) checked yet", sentence), (rid, sentence)


def test_sections_504_2_and_504_3_are_checked_not_listed_not_checked_yet():
    report = load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/6_coverage_report/"
                         "gov.ny.building.2025.rules.yaml")
    assert not set(report["not_checked_yet"]) & {"504.2", "504.3", "Table 504.3"}



def _story_item(rule, values, ctx, areas=(4205.0, 4336.5)):
    """The panel item of one story whose area is given as the measuring gives it: two readings, inside the exterior
    walls and to their outer faces (model_measurement.routes._story_areas)."""
    from design_checker import each_part
    story = {"id": "L1", "name": "Level 1", "measures": {}, "not_measured": {"story_building_area": "two readings"},
             "readings": {"story_building_area": [{"value": areas[0], "named": {"story_area_face": "inside"}},
                                                  {"value": areas[-1], "named": {"story_area_face": "outer_faces"}}]}}
    [item] = each_part.check_parts([rule], {"story": [story]}, values, ctx.allowed())["items"]
    return item


def test_an_area_row_shows_the_storys_area_against_the_tables(rules, ctx):
    """#495's eval (1): a Table 506.2 pass shows the story's area against the cell (A_t), never only "complies": its
    check is `construction_type in [...] or (...)`, followed into the branch that decides it. The twelve-unit's
    4,205 / 4,336.5 sq ft stories, R-2 with NFPA 13R, Type VB: 7,000 sq ft, so at least 2,663.5 to spare."""
    values = {**_given("R-2", "S13R", "VB", 3), "unwalled_covered_areas": False}
    item = _story_item(_area_rule(rules, "R-2", "S13R"), values, ctx)
    assert item["status"] == "complies"
    assert item["how_far"] == "at least 2,663.5 sq ft to spare"
    bar = item["limit_length"]
    assert (bar["measured"], bar["limit"], bar["unit"]) == (4336.5, 7000.0, "sq ft")
    assert bar["words"] == ("building area 4,205 to 4,336.5 sq ft, needs ≤ 7,000 sq ft (Table 506.2's A_t), or "
                            "≤ 12,250 sq ft with the most frontage increase (506.3)")
    # Table 504.4's stories, the same `or`: its stated count against its cell (R-2 13R Type VB: 3)
    item = _story_item(_rule(rules, "R-2"), values, ctx)
    assert (item["status"], item["how_far"]) == ("complies", "at the limit")


def test_the_frontage_band_says_how_far_over_the_table_and_the_frontage_it_needs(rules, ctx):
    """#495's eval (3): over A_t but within the most a frontage increase can add is a person's check, and its figure is
    how far over A_t with the least I_f that covers it, never the room left to A_t + 0.75 × NS ("913.5 sq ft to spare
    if confirmed"). H-2, NFPA 13, Type VB: A_t 3,000, NS 3,000."""
    values = {**_given("H-2", "NS", "VB", 3), "sprinklered_903_3_1_1": True, "unwalled_covered_areas": False}
    rule = _area_rule(rules, "H-2", "SM")
    item = _story_item(rule, values, ctx, (4336.5,))
    assert item["status"] == "needs_review"
    assert item["how_far"] == ("1,336.5 sq ft over the table's 3,000 sq ft; complies only with a frontage increase "
                               "(I_f) of at least 0.45")
    item = _story_item(rule, values, ctx)
    assert item["how_far"] == ("1,205 to 1,336.5 sq ft over the table's 3,000 sq ft; complies only with a frontage "
                               "increase (I_f) of at least 0.41 to 0.45, by reading")
    # over the most a frontage increase allows (5,250): a fail, how far over that
    item = _story_item(rule, values, ctx, (6000.0,))
    assert (item["status"], item["how_far"]) == \
        ("does_not_comply", "750 sq ft over the most a frontage increase allows (5,250 sq ft)")
    # the same over a special provision not stated: a person's check, the limit still named (review of #495's fixes)
    item = _story_item(rule, {**values, "special_height_area_provisions": None}, ctx, (6000.0,))
    assert (item["status"], item["how_far"]) ==         ("needs_review", "750 sq ft over the most a frontage increase allows (5,250 sq ft); see why")


def test_over_the_most_under_several_readings_names_the_limit_then_the_readings():
    """Review of #495's fixes: two readings both over the most a frontage increase allows, the nearer by less than a
    hundredth, say the direction, the limit and "under every reading", in that order."""
    from design_checker import panel_data, present
    got = panel_data._frontage_figures(present.FAILS, [5250.004, 5260.0], (3000.0, 3000.0, 0.75))
    assert got["how_far"] == "over the most a frontage increase allows (5,250 sq ft) under every reading"
    got = panel_data._frontage_figures(present.FAILS, [5300.0, 5360.0], (3000.0, 3000.0, 0.75))
    assert got["how_far"] == ("at least 50 sq ft over the most a frontage increase allows (5,250 sq ft) under every "
                              "reading")


def test_an_np_area_cells_fail_says_not_permitted(rules, ctx):
    """#495's eval (2): a Table 506.2 fail on an NP cell says the type isn't permitted, as Table 504.4's does, never
    the title alone. I-2 with NFPA 13, Type VB."""
    values = {**_given("I-2", "NS", "VB", 3), "sprinklered_903_3_1_1": True, "unwalled_covered_areas": False}
    item = _story_item(_area_rule(rules, "I-2", "SM"), values, ctx)
    assert (item["status"], item["reason"]) == \
        ("does_not_comply", "Level 1: Type of construction VB: not permitted (NP) in Group I-2")
    assert "how_far" not in item
    # a numbered cell over the most a frontage increase allows still says how far over
    values["construction_type"] = "VA"
    item = _story_item(_area_rule(rules, "I-2", "SM"), values, ctx, (10 ** 6,))
    assert item["status"] == "does_not_comply" and "not permitted" not in item["reason"]


def test_a_stated_13r_waiting_on_the_stories_says_so_in_the_line(rules, ctx):
    """#495's eval (4): NFPA 13R stated with the stories not stated: the row's line says what the 13R system waits on,
    as its card does, never "sprinkler system (NFPA 13R) not measured"."""
    from design_checker import code_scope
    values = code_scope.building_measures({"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r",
                                           "nfpa_13r_heights_within": True, "construction_type": "VB",
                                           "special_height_area_provisions": False, "unwalled_covered_areas": False})
    assert values.get("nfpa_13r_stated") is True and "sprinklered_903_3_1_2" not in values
    words = ("sprinkler system (NFPA 13R): stated, and counted only where 903.3.1.2's limits are known to hold; not "
             "stated yet: the stories above grade plane")
    item = _story_item(_area_rule(rules, "R-2", "S13R"), values, ctx)
    assert item["status"] == "needs_review"
    assert item["reason"] == f"Level 1: {words}"
    assert words in [c["words"] for c in item.get("causes") or []]
