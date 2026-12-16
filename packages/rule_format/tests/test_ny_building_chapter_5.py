"""New York's Building Code Chapter 5, the rules (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, B3): Table 504.4's
stories above grade plane by group, type of construction and sprinkler system. Every cell of the table is walked
against its rule: a number passes at it and fails one over (no special provision stated), UL passes, NP fails, and
the NS value of a row with note d (only for an existing building) is never a pass. The table here is typed from the
page images (pp.138-139) and agrees with the second reading's transcript row for row. Plain code, no AI."""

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
                assert _outcome(rule, given(1), ctx) == "needs_review", (column, kind)       # note d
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
        for section in ("402", "406.5", "412.2.1.1", "426.1.1", "503.1.1", "507", "510"):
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
