"""New York's Building Code Chapter 8 (interior finishes), the parts the means of egress turns on
(docs/decisions/2026-11-29_ny_building_chapter_8.md): Table 803.13's wall and ceiling finish classes by group, location
and sprinkler system, how a finish earns its class (803.1 to 803.12), its application (803.14, 803.15), floor finish in
exit enclosures and corridors (804), and 806's furnishings, trim, floor-wall base and lockers. No finish, its material's
test or its class is in the model (Revit carries a material's name, never its ASTM E84 class), so every flag is a
person's check, never a pass or a fail; Table 803.13's rows and 804.4.2's two lines are narrowed only by the stated
group and sprinkler system. Needs no code cache (the quotes are checked word for word by `python -m rule_format`
where the cache is)."""

import json
import re

import pytest

from rule_format.rulebook import REPO, Context, load, outcome

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
SECTIONS = NY / "2_extracted_text/gov.ny.building.2025.sections.jsonl"
LABELS = NY / "3_section_labels/gov.ny.building.2025.yaml"
PLAN = REPO / "docs/decisions/2026-11-29_ny_building_chapter_8.md"
CHAPTER_8 = re.compile(r"(Table )?80\d(\.\d+)*$")                    # 803.15.1.1, Table 803.13
# the definitions Chapter 8 brought in by the italics of its pieces (sources.yaml names none by hand)
DEFINITIONS = {"202:backing", "202:decorative_materials", "202:expanded_vinyl_wall_covering", "202:flame_spread",
               "202:flame_spread_index", "202:fabric_partition", "202:interior_floor_wall_base", "202:site_fabricated_stretch_system",
               "202:smoke_developed_index", "202:veneer"}
# The only facts a Chapter 8 flag may be narrowed by, each one the architect states
# the where-provided features (docs/decisions/2026-12-01_where_provided_features.md) may narrow a flag too: a building
# stated to have every one sees each flag as it did before them (their own walk: design_checker's
# test_where_provided_features.py)
from design_checker import code_scope as _code_scope  # noqa: E402
FEATURES = frozenset(_code_scope.WHERE_PROVIDED) | {_code_scope.RAMPS}
FEATURES_YES = {f: True for f in FEATURES}


def _narrowing(r) -> set:
    """The names a flag's applies_when reads besides the where-provided features (empty: it had none before them)."""
    from rule_format import formula as _formula
    return _formula.names(r["applies_when"]) - FEATURES if r.get("applies_when") else set()

NARROWED_BY = {"occupancy_group", "sprinklered_903_3_1_1", "sprinklered_903_3_1_2"}
GROUPS = ("A-1", "A-2", "A-3", "A-4", "A-5", "B", "E", "F-1", "F-2", "H-1", "H-2", "H-3", "H-4", "H-5", "I-1", "I-2",
          "I-3", "I-4", "M", "R-1", "R-2", "R-3", "R-4", "S-1", "S-2", "U")

# Table 803.13 as the page image prints it (p.264, lines 13-26, read on the page image 2026-11-29, and by the second
# reading's helper): each row's groups, then the SPRINKLERED and NONSPRINKLERED columns' classes for interior exit
# stairways and ramps and exit passageways, corridors and enclosures for exit access stairways and ramps, and rooms
# and enclosed spaces; the note letters each cell prints
CHART = {
    "a1_a2": (("A-1", "A-2"), "BBC", "AAB", {"non": "de"}),
    "a3_a4_a5": (("A-3", "A-4", "A-5"), "BBC", "AAC", {"spr": "f", "non": "df"}),
    "b_e_m_r1": (("B", "E", "M", "R-1"), "BCC", "ABC", {"spr": "m"}),
    "r4": (("R-4",), "BCC", "ABB", {}),
    "f": (("F-1", "F-2"), "CCC", "BCC", {}),
    "h": (("H-1", "H-2", "H-3", "H-4", "H-5"), "BBC", "AAB", {"spr": "g"}),
    "i1": (("I-1",), "BCC", "ABB", {}),
    "i2": (("I-2",), "BBB", "AAB", {"spr": "hi"}),
    "i3": (("I-3",), "AAC", "AAB", {"spr": "j"}),
    "i4": (("I-4",), "BBB", "AAB", {"spr": "hi"}),
    "r2": (("R-2",), "CCC", "BBC", {}),
    "r3": (("R-3",), "CCC", "CCC", {}),
    "s": (("S-1", "S-2"), "CCC", "BBC", {}),
}
# each row's line on p.264 and the label it starts with, as printed (the page image; the A-3 row's raised f is
# sources.yaml's misread put right)
ROW_LINES = {"a1_a2": (13, "A-1 & A-2"), "a3_a4_a5": (14, "A-3[fnf], A-4, A-5"), "b_e_m_r1": (15, "B, E, M, R-1"),
             "r4": (16, "R-4"), "f": (17, "F"), "h": (18, "H"), "i1": (19, "I-1"), "i2": (20, "I-2"), "i3": (21, "I-3"),
             "i4": (22, "I-4"), "r2": (23, "R-2"), "r3": (24, "R-3"), "s": (25, "S")}
# Table 803.13's notes, by the lines the page prints them on (p.264)
NOTE_LINES = {"d": 36, "e": 37, "f": 38, "g": 39, "h": 40, "i": 41, "j": 42, "m": 45}
# "not higher than" the class (803.13): a better class always does
OR_BETTER = {"A": "Class A", "B": "Class A or B", "C": "Class A, B or C"}
LOCATIONS = ("in interior exit stairways and ramps and exit passageways", "in corridors and enclosures for exit access "
             "stairways and ramps", "in rooms and enclosed spaces")


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def book():
    return load(RULEBOOK)["rules"]


@pytest.fixture(scope="module")
def rules(book):
    return {r["id"]: r for r in book}


@pytest.fixture(scope="module")
def pieces():
    rows = [json.loads(line) for line in SECTIONS.read_text(encoding="utf-8").splitlines()]
    return {p["id"]: p for p in rows[1:] if CHAPTER_8.match(p["id"])}


@pytest.fixture(scope="module")
def labels(pieces):
    return {k: v for k, v in load(LABELS)["labels"].items() if k in pieces}


# lines brought_in.misread empties (p.264 line 54: 803.15.1's stacked 3/4 put back on line 53): nothing to quote
EMPTIED = {(int(w.split()[0][2:]), int(w.split()[2]))
           for w, fixes in load(NY / "1_source_documents/sources.yaml")["documents"][0]["brought_in"]["misread"].items()
           if any(f.get("printed") == "" for f in fixes)}


def _rid(pid: str) -> str:
    """The id prefix the coverage report reads as naming a piece: general.bc_803_1_ for 803.1, general.bc_table_803_13_
    for Table 803.13."""
    return "general.bc_" + "".join(c if c.isalnum() else "_" for c in pid.lower()) + "_"


def _flags(book, pid):
    """The rules naming the piece itself: 803.1's, never 803.1.1's (the next character after the number is a word's)."""
    return [r for r in book if re.match(re.escape(_rid(pid)) + "_?[a-z]", r["id"])]


def _shown(rule: dict) -> str:
    """The note a flag's result shows (design_checker/egress.py's _flag_item): the first example's that needs review,
    its whitespace made single."""
    return " ".join(next((e["note"] for e in rule.get("examples") or []
                          if e.get("note") and e.get("expect") == "needs_review"), "").split())


def test_every_chapter_8_piece_brought_in_is_labeled_and_every_flag_has_its_own(pieces, labels, book):
    """Each piece is labeled, and each one labeled a flag has a flag whose id names it (the coverage report's own
    rule), so no requirement of these sections is left without a line in the check."""
    assert len(pieces) == 54 and set(labels) == set(pieces)
    for pid, v in labels.items():
        if v["label"] in ("flag", "rule"):
            assert _flags(book, pid), pid
            assert v["label"] == "flag" and all(r["kind"] == "flag" for r in _flags(book, pid)), pid


def test_every_chapter_8_flag_quotes_every_line_of_its_piece(pieces, labels, book):
    """The flags of a piece quote it whole, every exception with it; Table 803.13's flags together quote every row,
    heading and note."""
    for pid, v in labels.items():
        if v["label"] != "flag":
            continue
        quoted = {(s["page"], n) for r in _flags(book, pid) for s in r["sources"]
                  for n in range(s["lines"][0], s["lines"][1] + 1)} | EMPTIED
        for page, a, b in pieces[pid]["lines"]:
            assert all((page, n) in quoted for n in range(a, b + 1)), pid


def _refs(text: str) -> set[str]:
    out = set()
    for m in re.finditer(r"(?:Sections?|Tables?) ((?:\d{3,4}(?:\.\d+)*(?:\(\d\))?(?:, | and | or | through )?)+)", text):
        out |= set(re.findall(r"\d{3,4}(?:\.\d+)*(?:\(\d\))?", m.group(1)))
    out |= set(re.findall(r"Chapter \d+", text))
    out |= set(re.findall(r"\b(?:ASTM [A-Z]\d+|UL \d+[A-Z]?|NFPA \d+)", text))
    return out


TOKEN = re.compile(r"(?<![\d.-])\d{3,4}(?:\.\d+)*(?:\(\d\))?(?![\d.]*\d)|Chapter \d+|ASTM [A-Z]\d+|UL \d+[A-Z]?|NFPA \d+")


def _named(note: str) -> set[str]:
    """The sections, tables, chapters and standards a note names, each a whole token (803.1.1 never names 803.1)."""
    return {m.group(0).rstrip(".") for m in TOKEN.finditer(note)}


def test_every_section_a_chapter_8_piece_names_is_named_in_its_flags_words(labels, book):
    """Every section, table, chapter or standard a flagged piece's quoted words send to is named in the note the
    architect reads on its flag, each as a whole token, so a person's check never leaves out a section the law joins
    to it; the piece's own number aside."""
    for pid, v in labels.items():
        if v["label"] != "flag":
            continue
        for r in _flags(book, pid):
            quote = " ".join(s["quote"] for s in r["sources"])
            missing = sorted(x for x in _refs(quote) - {pid, pid.removeprefix("Table ")} if x not in _named(_shown(r)))
            assert not missing, (r["id"], missing)


# a number with its unit is a size, not a section ("1,000 square metres", "800 kW")
UNIT_NUMBER = re.compile(r"\b\d[\d,.]*(?= (?:square|feet|foot|inch|inches|percent|minutes|degrees|kW|persons))")


def _brought_in(token: str, ids: set[str]) -> bool:
    return any(p == token or p.startswith(token + ".") or p == "Table " + token for p in ids)


def test_every_section_a_chapter_8_note_names_is_brought_in_or_in_the_readmes_list(book):
    """A section, chapter or standard a Chapter 8 flag's note sends the architect to is brought in or named in the
    README's list of references not brought in."""
    rows = [json.loads(line) for line in SECTIONS.read_text(encoding="utf-8").splitlines()]
    ids = {p["id"] for p in rows[1:]}
    readme = (NY / "README.md").read_text(encoding="utf-8")
    listed = _named(readme.split("## References in the brought-in sections that are not brought in", 1)[1])
    missing = {}
    for r in book:
        if re.match(r"general\.bc_(table_)?80\d_", r["id"]):
            gone = sorted(t for t in _named(UNIT_NUMBER.sub("", _shown(r))) if not _brought_in(t, ids) and t not in listed)
            if gone:
                missing[r["id"]] = gone
    assert not missing, missing


def test_every_chapter_8_flag_is_a_persons_check(labels, book, ctx):
    """No finish's class is in the model: each flag needs review for a building that states nothing, never passes, and
    is narrowed only by the stated group and sprinkler system (NARROWED_BY); those narrowed are Table 803.13's rows and
    804.4.2's two lines and 806.5's Group A pyroxylin, every other flag shown for every building."""
    from rule_format import formula
    allowed = ctx.allowed()
    narrowed = set()
    for pid, v in labels.items():
        if v["label"] != "flag":
            continue
        for r in _flags(book, pid):
            assert r["kind"] == "flag" and "check" not in r, r["id"]
            assert outcome(r, {}, allowed) == "needs_review", r["id"]
            if _narrowing(r):
                assert _narrowing(r) <= NARROWED_BY, r["id"]
                narrowed.add(r["id"])
            else:
                for given in ({"occupancy_group": "U", "sprinklered_903_3_1_1": True},
                              {"occupancy_group": "R-2", "sprinklered_903_3_1_1": False}):
                    assert outcome(r, {**given, **FEATURES_YES}, allowed) == "needs_review", (r["id"], given)
    want = {f"general.bc_table_803_13__{row}_{col}" for row in CHART for col in ("sprinklered", "nonsprinklered")}
    want |= {"general.bc_table_803_13__u_no_restrictions", "general.bc_804_4_2_class_i_floors",
             "general.bc_804_4_2_class_ii_floors", "general.bc_806_5_pyroxylin_plastic"}
    assert narrowed == want


def _table_rows_law(group, s1, s2) -> set[str]:
    """Table 803.13's lines the law asks a person to check, written from the page (never from the rules): a group not
    stated may be any row, two or more groups every row (note c: each room's own occupancy governs); the SPRINKLERED
    columns where a system per 903.3.1.1 or 903.3.1.2 may protect the building (note l: unless both are stated no),
    the NONSPRINKLERED ones where it may not (unless either is stated yes)."""
    rows = [row for row, (groups, *_rest) in CHART.items() if group in (None, "mixed") or group in groups]
    out = set()
    if s1 is not False or s2 is not False:
        out |= {f"general.bc_table_803_13__{row}_sprinklered" for row in rows}
    if s1 is not True and s2 is not True:
        out |= {f"general.bc_table_803_13__{row}_nonsprinklered" for row in rows}
    if group in (None, "mixed", "U"):
        out.add("general.bc_table_803_13__u_no_restrictions")
    return out


def test_table_803_13s_rows_walked_over_every_group_and_sprinkler_statement(book, ctx):
    """Every group (and two or more, and none stated) by every statement of the two sprinkler facts (yes, no, not
    known): exactly the rows and columns the law reaches need review, every other is not applicable, and none ever
    passes or fails. A stated NFPA 13R system that doesn't count (sprinklered_903_3_1_2 no) leaves the nonsprinklered
    columns; one whose limits aren't known (left out) leaves both."""
    allowed = ctx.allowed()
    table = [r for r in book if r["id"].startswith("general.bc_table_803_13__")]
    assert len(table) == 27
    for group in GROUPS + ("mixed", None):
        for s1 in (True, False, None):
            for s2 in (True, False, None):
                given = {k: v for k, v in (("occupancy_group", group), ("sprinklered_903_3_1_1", s1),
                                           ("sprinklered_903_3_1_2", s2)) if v is not None}
                got = {r["id"] for r in table if outcome(r, given, allowed) == "needs_review"}
                assert got == _table_rows_law(group, s1, s2), given
                assert all(outcome(r, given, allowed) in ("needs_review", "not_applicable") for r in table)


def _row_note_classes(note: str) -> str:
    """The three classes a row flag's note states, by location, read back from its words."""
    out = ""
    for loc in LOCATIONS:
        m = re.search(r"(Class A, B or C|Class A or B|Class A) " + re.escape(loc), note)
        assert m, (loc, note[:200])
        out += {v: k for k, v in OR_BETTER.items()}[m.group(1)]
    return out


def test_table_803_13s_flags_state_the_pages_classes_and_quote_their_rows_and_notes(rules):
    """Each row flag's note states the page's three classes for its column set (CHART, read on the page image), and
    quotes its row's line, the heading, notes a, b, c, k and l, and every note letter its cells print."""
    for row, (groups, spr, non, notes) in CHART.items():
        for col, classes in (("sprinklered", spr), ("nonsprinklered", non)):
            r = rules[f"general.bc_table_803_13__{row}_{col}"]
            assert _row_note_classes(_shown(r)) == classes, r["id"]
            # review round 4: a 13R system counts only throughout Group R (903.3.1.2), said on every row
            assert "903.3.1.2 permits only throughout Group R occupancies" in _shown(r), r["id"]
            # review round 1: the classes first, the sprinkler condition after them
            assert re.match(r"Table 803\.13, [^:]+, (non)?sprinklered columns: interior wall and ceiling finish of Class",
                            _shown(r)), r["id"]
            lines = {(s["page"], n) for s in r["sources"] for n in range(s["lines"][0], s["lines"][1] + 1)}
            at, label = ROW_LINES[row]
            [line] = [s for s in r["sources"] if 13 <= s["lines"][0] <= 26]      # its own row's line, and no other row's
            assert line["lines"] == [at, at] and line["quote"].startswith(label + " "), r["id"]
            cells = re.sub(r"\[fn[^\]]*\]", "", line["quote"][len(label):]).split()
            assert "".join(cells) == spr + non, r["id"]               # the quoted row prints the chart's six classes
            assert all((264, n) in lines for n in [*range(3, 13), *range(27, 36), 43, 44]), r["id"]
            own = notes.get("spr" if col == "sprinklered" else "non", "")
            for letter in own:
                assert (264, NOTE_LINES[letter]) in lines, (r["id"], letter)
                assert f"note {letter}" in _shown(r), (r["id"], letter)


def test_the_chart_catches_a_class_changed(rules):
    """The pin for the reading back (review round 2: on a real rule, not a made-up note): Group R-2's nonsprinklered
    flag with its corridor class changed from B to C reads back differently from the page's."""
    note = _shown(rules["general.bc_table_803_13__r2_nonsprinklered"])
    assert _row_note_classes(note) == CHART["r2"][2] == "BBC"
    changed = note.replace("Class A or B in corridors", "Class A, B or C in corridors")
    assert _row_note_classes(changed) == "BCC" != CHART["r2"][2]


def test_note_b_is_said_where_it_reaches_and_never_for_group_i3(rules):
    """Note b's relaxation (in buildings less than three stories above grade plane, Class B nonsprinklered or Class C
    sprinklered in interior exit stairways and ramps) is said on every row but Group I-3's, which it leaves out."""
    for row in CHART:
        for col, cls in (("sprinklered", "Class C (sprinklered)"), ("nonsprinklered", "Class B (nonsprinklered)")):
            note = _shown(rules[f"general.bc_table_803_13__{row}_{col}"])
            if row == "i3":
                assert "note b doesn't reach Group I-3" in note and "less than three stories" not in note
            else:
                assert f"less than three stories above grade plane, {cls} is permitted in interior exit stairways " \
                       "and ramps" in note, (row, col)


def _floor_law(group) -> set[str]:
    """804.4.2's lines the law asks a person to check (p.265 lines 47-48): Class I in Groups I-1, I-2 and I-3, Class II
    in Groups A, B, E, H, I-4, M, R-1, R-2 and S; none in F, R-3, R-4 and U; any where the group isn't stated or there
    are two or more."""
    one = {"I-1", "I-2", "I-3"}
    two = {g for g in GROUPS if g[0] in "ABEHMS" or g in ("I-4", "R-1", "R-2")}
    out = set()
    if group in (None, "mixed") or group in one:
        out.add("general.bc_804_4_2_class_i_floors")
    if group in (None, "mixed") or group in two:
        out.add("general.bc_804_4_2_class_ii_floors")
    return out


def test_804_4_2s_lines_walked_over_every_group(book, ctx):
    allowed = ctx.allowed()
    floors = [r for r in book if r["id"].startswith("general.bc_804_4_2_")]
    assert len(floors) == 2
    for group in GROUPS + ("mixed", None):
        for s1 in (True, False, None):
            given = {k: v for k, v in (("occupancy_group", group), ("sprinklered_903_3_1_1", s1)) if v is not None}
            got = {r["id"] for r in floors if outcome(r, given, allowed) == "needs_review"}
            assert got == _floor_law(group), given


def test_chapter_8s_notes_keep_the_laws_numbers_and_conditions(rules):
    """Each flag's note keeps the numbers and conditions its page prints, read through the stacked fraction (803.15.1's
    1 3/4 inches) and the en-dash ranges (803.1.2's classes)."""
    want = {
        "general.bc_803_1_1_1_nfpa_286_criteria": ["40 kW", "not exceed 800 kW", "not exceed 1,000 square metres"],
        "general.bc_803_1_2_astm_e84_classes": ["Class A, flame spread index 0-25 and smoke-developed index 0-450",
                                                 "Class B, 26-75 and 0-450", "Class C, 76-200 and 0-450"],
        "general.bc_803_3_heavy_timber_in_exits": ["except in interior exit stairways, interior exit ramps and exit "
                                                   "passageways"],
        "general.bc_803_5_1_1_nfpa_265_criteria": ["8-foot by 12-foot walls", "not exceed 1,000 square metres"],
        "general.bc_803_5_2_textile_class_a_sprinklered": ["Class A flame spread index", "903.3.1.1 or 903.3.1.2"],
        "general.bc_803_14_stability": ["200 degrees F for not less than 30 minutes"],
        "general.bc_803_15_1_direct_attachment": ["not exceeding 1 3/4 inches"],
        "general.bc_803_15_1_1_furred_construction": ["not more than 8 feet in every direction"],
        "general.bc_803_15_2_set_out_construction": ["Class A finish", "protected on both sides"],
        "general.bc_803_15_4_thin_finish_materials": ["not more than 1/4 inch thick"],
        "general.bc_804_2_floor_classification": ["0.45 watts/cm2 or greater", "0.22 watts/cm2 or greater"],
        "general.bc_804_4_2_class_i_floors": ["not less than Class I", "Class II is permitted there"],
        "general.bc_804_4_2_class_ii_floors": ["not less than Class II", "DOC FF-1"],
        "general.bc_806_1_furnishings_and_decorations": ["obstruct exits, access to them, egress from them or their "
                                                         "visibility"],
        "general.bc_806_2_combustible_decorative_materials": ["no more than 10 percent", "up to 75 percent",
                                                             "up to 50 percent", "wall pads and crash pads",
                                                             "are interior finish, meet Section 803"],   # round 2
        "general.bc_806_4_decorative_material_tests": ["NFPA 701", "at most 100 kW", "NFPA 289"],
        "general.bc_803_13_finish_by_occupancy": ["the room's or space's own occupancy group (note c"],   # round 3
        "general.bc_806_6_interior_trim": ["at least a Class C", "(not counting handrails and guardrails) covers no "
                                           "more than 10 percent"],                  # review round 1: never "but"
        "general.bc_803_1_finish_classification": ["except as 803.1.3 to 803.15 provide"],
        "general.bc_806_7_floor_wall_base": ["6 inches or less", "not less than Class II",
                                             "it is Class I (except interior trim that meets 806.6)"],   # round 4
        "general.bc_806_8_combustible_lockers": ["Section 803", "Class C per 803.1.2"],
    }
    for rid, words in want.items():
        for w in words:
            assert w in _shown(rules[rid]), (rid, w)
    for rid in ("general.bc_804_2_floor_classification", "general.bc_804_3_floor_testing_and_identification",
                "general.bc_804_4_1_pill_test", "general.bc_804_4_2_class_i_floors",
                "general.bc_804_4_2_class_ii_floors"):
        assert "are exempt (804.1)" in _shown(rules[rid]), rid          # 804.1's exception, said on every 804 flag


def test_chapter_8_rules_sit_in_book_order_between_chapters_7_and_9(book):
    """Chapter 8's flags sit together in book order, after Chapter 7's and before Chapter 9's (one rulebook, each
    chapter's block in book order)."""
    ids = [r["id"] for r in book]
    eight = [i for i, rid in enumerate(ids) if re.match(r"general\.bc_(table_)?8\d\d_", rid)]
    assert eight == list(range(eight[0], eight[-1] + 1)) and len(eight) == 67
    assert re.match(r"general\.bc_(table_)?7\d\d_", ids[eight[0] - 1])
    assert re.match(r"general\.bc_(table_)?9\d\d_", ids[eight[-1] + 1])

    def key(rid):
        m = re.match(r"general\.bc_(?:table_)?((?:\d+_)+)", rid)
        return [int(x) for x in m.group(1).strip("_").split("_")]
    assert [key(ids[i]) for i in eight] == sorted(key(ids[i]) for i in eight)


def test_the_plans_counts_are_the_datas(labels, book):
    """The plan's status line (pieces, definitions, numbers read a second time, flags, pointers) is worked out from
    the data, so it can't drift."""
    rows = [json.loads(line) for line in SECTIONS.read_text(encoding="utf-8").splitlines()]
    ids = {p["id"] for p in rows[1:]}
    assert DEFINITIONS <= ids
    read = set(labels) | DEFINITIONS
    numbers = sum(len(load(NY / "text_verification.yaml")["pieces"][p]["numbers"]) for p in read)
    flagged = sum(v["label"] == "flag" for v in labels.values())
    pointers = sum(v["label"] == "reference" for v in labels.values())
    headings = sum(v["label"] == "not_for_checking" for v in labels.values())
    flags = sum(bool(re.match(r"general\.bc_(table_)?8\d\d_", r["id"])) for r in book)
    plan = " ".join(PLAN.read_text(encoding="utf-8").split())
    assert f"{len(labels)} pieces and {len(DEFINITIONS)} definitions, {len(read)} pieces read a second time " \
           f"({numbers} numbers" in plan
    assert f"{flagged} pieces labeled flags, {pointers} pointers or permissions and {headings} headings" in plan
    assert f"{flags} flags" in plan
