"""The 106 Ithaca Rd report against the architects' own spreadsheet, and each safeguard of the report."""

from pathlib import Path

import openpyxl
import pytest
import yaml

from project_report import report
from project_report.report import OUTPUT_EXTRA, OUTPUT_HEADERS, build, load_project, output_path, tables
from rule_export.workbook import INK, citer, contents, page_link
from rule_format.rulebook import REPO, Context, load, outcome, rulebook_for

SITE = REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/spreadsheet_design.yaml"
J = REPO / "regulations/jurisdictions/new_york/ithaca_city"
COL = {h: i for i, h in enumerate(OUTPUT_HEADERS + OUTPUT_EXTRA)}


@pytest.fixture(scope="module")
def t():
    return tables(SITE)


@pytest.fixture(scope="module")
def theirs():
    return openpyxl.load_workbook(REPO / load(SITE)["spreadsheet"], data_only=True)


def rows_by_id(t):
    return {r[COL["Rule id"]]: r for r in t["output"] + t["not_applicable"]}


def write_project(tmp_path, **changes):
    project = load(SITE)
    project.update(changes)
    path = tmp_path / "p.yaml"
    path.write_text(yaml.safe_dump(project, sort_keys=False), encoding="utf-8")
    return path


def test_same_pass_fail_as_the_architects_on_all_11_rows(t, theirs):
    design, ours = load(SITE), rows_by_id(t)
    checked = 0
    for row in theirs["Output"].iter_rows(min_row=3):
        if row[0].value:
            rule = design["compare"][row[0].value]
            assert ours[rule][COL["Error"]] == row[6].value, f"{row[0].value}: they say {row[6].value}"
            checked += 1
    assert checked == 11


def test_tab_names_and_headers_are_theirs_with_ours_after(t, theirs):
    wb = build(t)
    assert theirs.sheetnames == ["Inputs", "Output"] and wb.sheetnames == ["Inputs", "Output", report.TRACE_TAB]
    header = [c.value for c in wb["Output"][2]]
    assert header[:7] == [c.value for c in theirs["Output"][2]][:7]
    assert header[7:] == report.OUTPUT_SHOWN               # the rule ids and formulas: on the last tab
    assert [c.value for c in wb[report.TRACE_TAB][2]] == report.TRACE_HEADERS
    assert [c.value for c in wb["Inputs"][2]][:3] == [c.value for c in theirs["Inputs"][2]][:3]
    ws = wb["Inputs"]
    at = next(r for r in range(1, ws.max_row + 1) if ws.cell(r, 1).value == "Table parameters")
    assert [c.value for c in ws[at]][:3] == [c.value for c in theirs["Inputs"][19]][:3]


def test_every_result_comes_from_outcome(t):
    ctx = Context.for_jurisdiction(J)
    values = {k: m["value"] for k, m in load(SITE)["measurements"].items()}
    rules = load(rulebook_for(J, "R-1b"))["rules"]
    ours = rows_by_id(t)
    assert set(ours) == {r["id"] for r in rules}                        # every rule, none dropped
    for r in rules:
        assert ours[r["id"]][COL["Error"]] == report.RESULT[outcome(r, values, {"use": ctx.uses})]


def test_every_row_cites_its_rules_first_source(t):
    documents = {d["file"]: d for d in load(J / "1_source_documents/sources.yaml")["documents"]}
    rules = {r["id"]: r for r in load(rulebook_for(J, "R-1b"))["rules"]}
    for rows, links in ((t["output"], t["output_links"]), (t["not_applicable"], t["not_applicable_links"])):
        for row, link in zip(rows, links, strict=True):
            s = rules[row[COL["Rule id"]]]["sources"][0]
            assert row[COL["PDF page"]] == s["page"]
            assert row[COL["Citation"]] == citer(J, documents)(s) and row[COL["Citation"]].startswith(
                documents[s["file"]]["title"])
            assert row[COL["City's exact words"]] == " ".join(s["quote"].split())
            assert link == page_link(J, documents, s["file"], s["page"])


def test_rear_yard_limit_is_worked_out_for_this_lot(t):
    row = rows_by_id(t)["R-1b.rear_yard"]
    assert (row[COL["Table limit"]], row[COL["Proposed"]], row[COL["Units"]], row[COL["Error"]]) == \
        ("≥ 22.5", 25, "ft", "PASS")
    assert row[COL["Formula"]] == "rear_yard >= max(min(0.25 * lot_depth, 50), 20)"


def test_says_which_rulebook_it_used(t):
    assert all(r[COL["Rulebook"]].startswith("R-1b.yaml (") for r in t["output"])


def test_hand_drafted_rulebook_is_preferred(tmp_path):
    rules = tmp_path / "5_zoning_rules"
    (rules / "drafted").mkdir(parents=True)
    (rules / "drafted/X.yaml").write_text("rules: []", encoding="utf-8")
    assert rulebook_for(tmp_path, "X") == rules / "drafted/X.yaml"
    (rules / "X.yaml").write_text("rules: []", encoding="utf-8")
    assert rulebook_for(tmp_path, "X") == rules / "X.yaml"
    assert rulebook_for(tmp_path, "Y") is None


def test_a_missing_measurement_needs_review_with_a_reason(tmp_path):
    measurements = load(SITE)["measurements"]
    del measurements["rear_yard"]
    rows = rows_by_id(tables(write_project(tmp_path, measurements=measurements)))
    assert rows["R-1b.rear_yard"][COL["Error"]] == "NEEDS REVIEW"
    assert "rear_yard" in rows["R-1b.rear_yard"][COL["Why it needs review"]]
    # the height rule is `building_height <= 35 or (the bonus's raised yards ...)`: 35 ft is within 35 ft, so it
    # complies whatever the rear yard is (three-valued logic: true or unknown is true), with no reason needed
    assert rows["R-1b.height"][COL["Error"]] == "PASS" and not rows["R-1b.height"][COL["Why it needs review"]]


def test_every_needs_review_row_has_a_reason(tmp_path):
    measurements = load(SITE)["measurements"]
    measurements["use"]["value"] = "not_a_city_use"         # whether rules apply can't be decided
    measurements["lot_width"]["value"] = -5                 # an unusable number
    t = tables(write_project(tmp_path, measurements=measurements))
    review = [r for r in t["output"] if r[COL["Error"]] == "NEEDS REVIEW"]
    assert len(review) >= 3
    assert all(r[COL["Why it needs review"]] for r in review)
    assert all(not r[COL["Why it needs review"]] for r in t["output"] if r[COL["Error"]] != "NEEDS REVIEW")


def test_the_reason_follows_the_checkers_order_and_names_the_value(tmp_path):
    measurements = load(SITE)["measurements"]
    del measurements["use"]                                  # every rule's applicability is now unknown
    measurements["stories"]["value"] = "3"                   # text, not a number
    rows = rows_by_id(tables(write_project(tmp_path, measurements=measurements)))
    # A flag whose applicability can't be decided says so, not "a person decides".
    assert rows["R-1b.parking_other_uses"][COL["Why it needs review"]] == \
        "Can't tell whether this rule applies: missing measurement: use."
    assert rows["R-1b.stories"][COL["Why it needs review"]] == "Can't check: unusable value: stories = '3'."
    assert rows["R-1b.stories"][COL["Proposed"]] == "'3'"   # shown as text, never as a usable number


def test_table_parameters_keep_the_formulas_brackets(t):
    params = {row[3]: row[1] for row in t["parameters"]}
    assert params["R-1b.parking_one_family"] == \
        "parking_spaces ≥ (1 if sleeping_rooms ≤ 3 else 2 + 1 * max(sleeping_rooms - 5, 0))"
    assert params["R-1b.rear_yard"] == "rear_yard ≥ max(min(0.25 * lot_depth, 50), 20)"


def test_the_reason_blames_only_what_the_checker_read():
    kinds = report.MEASURE_KINDS
    values = {"sleeping_rooms": 2, "lot_area": 5000, "parking_spaces": 1}       # lot_width not given
    branch = "(1000 if sleeping_rooms <= 3 else lot_width)"                    # lot_width: branch not taken
    rule = {"id": "x", "kind": "rule", "check": "parking_spaces >= 1",
            "review_when": [{"when": f"lot_area > {branch}", "reason": "big lot"}]}
    assert outcome(rule, values, {}) == "needs_review"
    assert report.needs_review_reason(rule, values, kinds) == "big lot"
    rule = {"id": "y", "kind": "flag", "applies_when": f"lot_area > {branch}"}
    assert outcome(rule, values, {}) == "needs_review"
    assert report.needs_review_reason(rule, values, kinds) == "A judgment call: a person decides (this rule is a flag)."


def test_the_reason_names_every_measure_the_checker_needs():
    kinds = report.MEASURE_KINDS
    rule = {"id": "x", "kind": "rule", "check": "side_yard_smaller >= 10 and side_yard_larger >= 10"}
    assert report.needs_review_reason(rule, {}, kinds) == \
        "Can't check: missing measurement: side_yard_smaller, side_yard_larger."
    rule = {"id": "x", "kind": "rule", "check": "rear_yard >= max(min(0.25 * lot_depth, 50), 20)"}
    assert report.needs_review_reason(rule, {"rear_yard": -1}, kinds) == \
        "Can't check: missing measurement: lot_depth; unusable value: rear_yard = -1."
    # An if-else whose test can't be worked out blames only the test, never either branch.
    rule = {"id": "x", "kind": "rule", "check": "parking_spaces >= (1 if sleeping_rooms <= 3 else lot_width)"}
    assert report.needs_review_reason(rule, {"parking_spaces": 1}, kinds) == \
        "Can't check: missing measurement: sleeping_rooms."
    # A test that isn't true/false: the formula is wrong for every value (its types), whatever is missing: the reason.
    rule = {"id": "x", "kind": "rule", "check": "parking_spaces >= (1 if lot_width else sleeping_rooms)"}
    assert report.needs_review_reason(rule, {"lot_width": 50}, kinds) == \
        "Can't check: can't be worked out (an if needs a true/false test)."


def test_every_shown_limit_uses_one_symbol_style():
    assert report.table_values("lot_area / 2 >= 100") == "lot_area / 2 ≥ 100"


def test_check_fails_when_a_report_is_missing(tmp_path, monkeypatch, capsys):
    from project_report import __main__ as cli
    project = write_project(tmp_path)
    monkeypatch.setattr(cli, "projects", lambda: [project])
    assert cli.main(["--check"]) == 1
    assert "missing" in capsys.readouterr().out
    assert cli.main([str(project)]) == 0 and cli.main(["--check"]) == 0


def test_rules_that_dont_apply_are_listed_not_dropped(t):
    assert {r[COL["Rule id"]] for r in t["not_applicable"]} == {
        "R-1b.lot_area_other_use", "R-1b.lot_width_other_use", "R-1b.parking_other_uses"}
    assert all(r[COL["Error"]] == "NOT APPLICABLE" for r in t["not_applicable"])
    assert all(r[COL["Error"]] != "NOT APPLICABLE" for r in t["output"])


@pytest.mark.parametrize("change, message", [
    ({"zone": "R-9z"}, "no rulebook"),
    ({"zoen": "R-1b"}, "unknown field"),
    ({"measurements": {"rear_yrd": {"value": 1, "from": "x"}}}, "isn't in measures.yaml"),
    ({"measurements": {"rear_yard": {"value": 1}}}, "where it comes from"),
    ({"measurements": {"rear_yard": {"value": 1, "from": None}}}, "where it comes from"),
    ({"measurements": {"rear_yard": {"value": 1, "from": "  "}}}, "where it comes from"),
    ({"measurements": {"rear_yard": {"value": [1], "from": "x"}}}, "number or text"),
    ({"measurements": {"rear_yard": {"value": True, "from": "x"}}}, "number or text"),
    ({"measurements": {"rear_yard": {"value": float("nan"), "from": "x"}}}, "number or text"),
    ({"measurements": {"rear_yard": {"value": float("inf"), "from": "x"}}}, "number or text"),
])
def test_a_bad_project_file_is_refused(tmp_path, change, message):
    with pytest.raises(ValueError, match=message):
        load_project(write_project(tmp_path, **change))


def test_text_is_never_run_as_a_formula(tmp_path):
    measurements = load(SITE)["measurements"]
    measurements["lot_area"]["from"] = '=HYPERLINK("http://x")'
    wb = build(tables(write_project(tmp_path, measurements=measurements)))
    cell = next(c for row in wb["Inputs"].iter_rows() for c in row if c.value == '=HYPERLINK("http://x")')
    assert cell.data_type == "s"


def test_output_is_deterministic():
    assert contents(build(tables(SITE))) == contents(build(tables(SITE)))


def test_committed_example_matches_a_fresh_build():
    assert contents(openpyxl.load_workbook(output_path(SITE))) == contents(build(tables(SITE)))



@pytest.mark.parametrize("text, match", [("- title: x\n", "must be a mapping of fields"),
                                         ("title: x\njurisdiction: x\nzone: R-1b\nmeasurements:\n- lot_width\n",
                                          "measurements must be a mapping"),
                                         ("title: x\njurisdiction:\nzone: R-1b\nmeasurements: {}\n", "'jurisdiction' must be text"),
                                         ("title: x\njurisdiction: 5\nzone: R-1b\nmeasurements: {}\n", "'jurisdiction' must be text"),
                                         ("title: x\njurisdiction: a\nzone: 7\nmeasurements: {}\n", "'zone' must be text"),
                                         ("title: [x\n", "can't read the project file")])
def test_a_project_file_of_the_wrong_shape_gets_a_plain_message(tmp_path, text, match):
    from project_report.report import load_project
    path = tmp_path / "project.yaml"
    path.write_text(text, encoding="utf-8")
    with pytest.raises(ValueError, match=match):
        load_project(path)



def test_a_folder_that_is_not_a_jurisdiction_gets_a_plain_message(tmp_path):
    from project_report.report import load_project
    j = tmp_path / "j"
    (j / "5_zoning_rules").mkdir(parents=True)
    (j / "5_zoning_rules/R-1b.yaml").write_text("district: R-1b\nrules: []\n", encoding="utf-8")
    path = tmp_path / "project.yaml"
    path.write_text(f"title: x\njurisdiction: {j}\nzone: R-1b\nmeasurements: {{}}\n", encoding="utf-8")
    with pytest.raises(ValueError, match="isn't a jurisdiction folder"):
        load_project(path)



def test_a_rulebook_that_fails_the_rule_checks_gives_no_report(monkeypatch):
    """A rule whose quote isn't the city's words (edited locally, never checked) must never give PASS."""
    def change(path, data):
        if path.parent.name == "5_zoning_rules":
            data["rules"][0]["sources"][0]["quote"] = "made up words not in the law"
        return data
    report = _patched_load(monkeypatch, change)
    with pytest.raises(ValueError, match="doesn't pass the rule checks"):
        report.tables(SITE)


def _patched_load(monkeypatch, change):
    """report.load and the rule checker's load, with `change(path, data)` applied to what they read. The checks are
    frozen (rule_format/published.py): a rulebook so edited is never published, so the report here reads what the
    validation, compile_zoning, says of it, live."""
    import project_report.report as report
    import rule_format.rulebook as rulebook
    from rule_format import published
    real = rulebook.load
    def load(path):
        return change(Path(path), real(path))
    monkeypatch.setattr(rulebook, "load", load)
    monkeypatch.setattr(report, "load", load)
    monkeypatch.setattr(report, "frozen", lambda j, b: {**published.compile_zoning(j, b), "book": None})
    return report


def test_a_rulebook_whose_district_isnt_its_file_name_gives_no_report(monkeypatch):
    def change(path, data):
        if path.parent.name == "5_zoning_rules":
            data["district"] = "R-2"
            for rule in data["rules"]:
                rule["id"] = "R-2." + rule["id"].split(".", 1)[1]
        return data
    report = _patched_load(monkeypatch, change)
    with pytest.raises(ValueError, match="doesn't match the file name"):
        report.tables(SITE)


def test_a_uses_list_that_fails_its_checks_gives_no_report(monkeypatch):
    def change(path, data):
        if path.name == "uses.yaml":
            for entry in data.values():
                entry["sources"] = []
        return data
    report = _patched_load(monkeypatch, change)
    with pytest.raises(ValueError, match="needs at least one source"):
        report.tables(SITE)


def test_a_rulebook_that_isnt_valid_yaml_gives_a_plain_refusal(monkeypatch):
    def change(path, data):
        if path.parent.name == "5_zoning_rules":
            raise yaml.YAMLError("bad")
        return data
    report = _patched_load(monkeypatch, change)
    with pytest.raises(ValueError, match="can't read file"):
        report.tables(SITE)



def test_a_broken_source_list_gives_a_plain_refusal(monkeypatch):
    report = _patched_load(monkeypatch, lambda path, data: {} if path.name == "sources.yaml" else data)
    with pytest.raises(ValueError, match="its sources can't be read"):
        report.tables(SITE)



def test_the_report_looks_like_the_architects_sheet(t):
    """Their columns in their font, ink and widths; FAIL in their red; ours set apart after theirs."""
    theirs = openpyxl.load_workbook(REPO / "test_data/answer_keys/new_york/ithaca_city/Gordium_Single_Family_Simple_v1.xlsx")
    wb = build(t)
    for tab, n in (("Inputs", 3), ("Output", 7)):
        a, b = theirs[tab], wb[tab]
        for c in range(1, n + 1):
            letter = openpyxl.utils.get_column_letter(c)
            if letter in a.column_dimensions and a.column_dimensions[letter].customWidth:   # widths they set
                assert b.column_dimensions[letter].width == a.column_dimensions[letter].width, (tab, letter)
            for row in (1, 2, 4):              # title, headers, a body row (their E3 alone is 10 pt)
                x, y = a.cell(row=row, column=c), b.cell(row=row, column=c)
                if x.value is not None and y.value is not None:
                    assert (y.font.name, y.font.sz, bool(y.font.b)) == (x.font.name, x.font.sz, bool(x.font.b)), (tab, row, c)
                    assert y.font.color.rgb.endswith(INK) and x.font.color.rgb.endswith(INK), (tab, row, c)
    out = wb["Output"]
    error = OUTPUT_HEADERS.index("Error") + 1
    fails = [r for r in range(3, out.max_row + 1) if out.cell(row=r, column=error).value == "FAIL"]
    assert fails and all(out.cell(row=r, column=error).font.color.rgb.endswith("FF0000") for r in fails)
    assert theirs["Output"]["G8"].font.color.rgb.endswith("FF0000")                 # their FAIL color
    first_ours = len(OUTPUT_HEADERS) + 1
    assert out.cell(row=2, column=first_ours).fill.fgColor.rgb == report.OURS_FILL
    assert out.cell(row=2, column=first_ours - 1).fill.fill_type is None             # theirs stay plain
    assert out.cell(row=3, column=first_ours).border.left.style == "medium"
    # our key never gives one of their key's colors a different meaning (their Inputs E3:F4: yellow, grey)
    their_key = {theirs["Inputs"].cell(row=r, column=5).fill.fgColor.rgb: theirs["Inputs"].cell(row=r, column=6).value
                 for r in (3, 4)}
    assert their_key == {"FFFFF1BF": "hard-code", "FFEDF0F2": "formula"}
    ins = wb["Inputs"]
    ours_key = {ins.cell(row=r, column=c).fill.fgColor.rgb: ins.cell(row=r, column=c + 1).value
                for r in range(3, 6) for c in range(1, 12) if ins.cell(row=r, column=c).fill.fill_type
                and ins.cell(row=r, column=c + 1).value and ins.cell(row=r, column=c).value is None}
    assert ours_key and report.OURS_FILL in ours_key
    for color, meaning in ours_key.items():
        assert color not in their_key or their_key[color] == "hard-code" and "typed" in meaning, (color, meaning)
    # the table parameters keep the inputs' widths; only their Link column (E) gets its own
    assert [ins.column_dimensions[c].width for c in "ABCDE"] == [*report.INPUT_WIDTHS, 10]


def test_the_workbook_is_in_an_architects_words(t):
    """Architect review in Rhino (P1-4): the report read as an engineering file. Its Inputs and Output tabs now
    show titles, not measure names; lengths in feet and inches and areas in square feet (rounded never in the
    design's favour: a proposed value toward failing its limit); no file names; no "a column Gordium adds"."""
    import re
    wb = build(t)
    text = [str(c.value) for tab in ("Inputs", "Output") for r in wb[tab].iter_rows() for c in r if c.value is not None]
    snake = [x for x in text if re.search(r"\b[a-z]+_[a-z_]+\b", x) and "http" not in x]
    assert not snake, snake[:5]
    assert not [x for x in text if re.search(r"\d\.\d{3,}", x)], "long decimals"
    assert not [x for x in text if ".3dm" in x or ".yaml" in x or "a column Gordium adds" in x]
    out = wb["Output"]
    head = [c.value for c in out[2]]
    rear = next(r for r in out.iter_rows(min_row=3, values_only=True) if r[0] and r[0].startswith("Rear yard"))
    assert rear[head.index("Table limit")] == "≥ 22'-6\"" and rear[head.index("Proposed")] == "25'-0\""
    from project_report import plain
    assert plain.proposed(24.9999, "ft", "≥ 25") == "24'-11 7/8\""      # never rounded up to 25'-0"
    assert plain.proposed(35.0001, "ft", "≤ 35") == "35'-0 1/8\""       # never rounded down to 35'-0"


def test_a_limit_worked_out_from_the_lot_is_written_apart_from_the_proposed_value():
    """Skeptic, 2026-12-02: B-1a's rear yard on a 100.03 ft deep lot needs ≥ 15.0045 ft; the Table limit read "≥ 15",
    so a 15.004 ft yard read "15.004 ft, needs ≥ 15 ft", as meeting it. The limit is written apart from the value."""
    from design_checker import check
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, units = report.limit_and_proposed("rear_yard >= max(min(0.15 * lot_depth, 20), 10)",
                                                       {"rear_yard": 15.004, "lot_depth": 100.03}, MEASURE_KINDS, {})
    assert (limit, proposed) == ("≥ 15.0045", 15.004)      # the limit to within the checker's equality, never "≥ 15"
    row = {"Table limit": limit, "Proposed": proposed, "Units": "ft", "Requirement": "Rear yard"}
    said = check._amount(row)
    # the figure and the limit read apart, the right way round, and the shortfall is never 0
    assert "15 ft, needs ≥ 15 ft" not in said and "(0.001 ft short)" in said, said
    got, need = said.split(" ft, needs ≥ ")[0].split()[-1], said.split(" ft, needs ≥ ")[1].split()[0]
    assert float(got) < float(need), said


def test_a_value_set_against_two_limits_is_written_apart_from_both():
    """Skeptic round 3: front_yard 5.0049998 against ≥ 5.0050003 (equal to the checker) and ≥ 5.006 read "5.01"
    beside "≥ 5.01; ≥ 5.01", as meeting both; an equal limit is written as the value is, the other apart from it."""
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, _ = report.limit_and_proposed("front_yard >= 5.0050003 and front_yard >= 5.006",
                                                   {"front_yard": 5.0049998}, MEASURE_KINDS, {})
    # equal to the first (to the checker: it meets it) reads equal; the second, which it fails, reads apart and under
    assert (limit, proposed) == ("≥ 5.005; ≥ 5.006", "5.005"), (limit, proposed)


def test_a_strict_limit_equal_to_the_value_reads_equal_beside_it():
    """Skeptic round 3: rear_yard 41.6165 against "< 41.6165" (failed by equality) read "< 41.62" beside "41.6165"."""
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, _ = report.limit_and_proposed(
        "rear_yard > 41.6164995 or rear_yard >= 41.6165 or rear_yard < 41.6165 or rear_yard <= 41.616503",
        {"rear_yard": 41.6165}, MEASURE_KINDS, {})
    assert "< 41.6165" in limit and proposed == "41.6165", (limit, proposed)



def test_a_strict_limit_worked_out_from_the_lot_and_failed_by_equality_reads_at_the_limit():
    """Skeptic round 4: rear_yard 41.6165003 against < 0.25 x 166.466 (41.6165, failed by equality) read "41.617 ft,
    needs < 41.62 ft (0.003 ft over)"; the amount line now finds the real comparison and reads it as it is."""
    from design_checker import check
    from rule_format.rulebook import MEASURE_KINDS
    values = {"rear_yard": 41.6165003, "lot_depth": 166.466}
    limit, proposed, units = report.limit_and_proposed("rear_yard < 0.25 * lot_depth", values, MEASURE_KINDS, {})
    # failed by equality: both one number (skeptic round 4: written apart, "> 11.009239" beside 11.00923919 read met)
    assert (limit, proposed) == ("< 41.6165", 41.6165)
    row = {"Table limit": limit, "Proposed": proposed, "Units": "ft", "Requirement": "Rear yard"}
    rule = {"id": "x", "check": "rear_yard < 0.25 * lot_depth"}
    said = check._amount(row, rule, {k: {"value": v} for k, v in values.items()})
    assert said == "Rear yard 41.6165 ft, needs < 41.6165 ft (at the limit)", said     # at a strict limit: a fail



def test_a_value_equal_to_its_limit_that_complies_reads_as_the_limit():
    """Skeptic round 5: front_yard 24.99999999 against ≥ 25 complies (equal to the checker) but its Proposed, rounded
    toward failing, read 24'-11 7/8"; it reads as the limit."""
    from rule_format.rulebook import MEASURE_KINDS
    assert report.limit_and_proposed("front_yard >= 25", {"front_yard": 24.99999999}, MEASURE_KINDS, {})[:2] == ("≥ 25", 25)


def test_a_row_of_several_limits_on_one_measure_reads_its_fail_by_the_checkers_verdict():
    """Skeptic round 5: home occupation (≤ 500 and ≤ a quarter of the unit) on 1,250.220674281717 sf with
    312.55516957042926 sf fails (the checker compares exactly), but read "≤ 500; ≤ 312.56" beside "312.56"."""
    from rule_format.rulebook import MEASURE_KINDS
    values = {"home_occupation_unit_area": 1250.220674281717, "home_occupation_area": 312.55516957042926}
    check = "home_occupation_area <= 500 and home_occupation_area <= 0.25 * home_occupation_unit_area"
    from rule_format import formula
    assert formula.evaluate(check, values, MEASURE_KINDS) is False
    limit, proposed, _ = report.limit_and_proposed(check, values, MEASURE_KINDS, {})
    quarter = float(limit.split("; ≤ ")[1])
    assert float(proposed) > quarter, (limit, proposed)           # reads over the limit it fails


def test_a_pass_at_a_worked_out_limit_reads_equal_in_feet_and_counts():
    """Skeptic round 6: 22.5175 ft against ≥ 0.25 x 90.07 (exactly the limit) read 22'-6 1/8" beside ≥ 22'-6 1/4",
    and 2.0040005 spaces against ≤ 2.004 read 2.004 beside "≤ 2": passes read as fails."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, _ = report.limit_and_proposed("rear_yard >= max(min(0.25 * lot_depth, 50), 20)",
                                                   {"rear_yard": 22.5175, "lot_depth": 90.07}, MEASURE_KINDS, {})
    assert plain.limit(limit, "ft")[2:] == plain.proposed(proposed, "ft", limit), (limit, proposed)
    limit, proposed, _ = report.limit_and_proposed("parking_spaces <= 2.004", {"parking_spaces": 2.0040005}, MEASURE_KINDS, {})
    assert (limit, proposed) == ("≤ 2.004", 2.004), (limit, proposed)


def test_the_workbook_reads_a_pass_as_met_and_a_fail_as_missed():
    """2026-12-02, the coordinator: no pass may read as a fail, and no fail as a pass."""
    from project_report import plain
    for lim, value, unit, both in [("≥ 15.015", 15.016, "ft", ("≥ 15'-0 3/16\"", "15'-0 3/16\"")),
                                   ("≤ 2100.36", 2100.35, "sf", ("≤ 2,100.36 sf", "2,100.35 sf")),
                                   ("≥ 15.015", 15.014, "ft", ("≥ 15'-0 1/4\"", "15'-0 1/8\""))]:
        assert (plain.limit(lim, unit, None, value), plain.proposed(value, unit, lim)) == both
    lim, value = "front_yard ≥ 26.01 or building_height ≤ 35", "front_yard = 26.01; building_height = 36.01"
    assert plain.limit(lim, "ft", None, value).startswith("Front yard ≥ 26'-0 1/8\"")
    assert plain.proposed(value, "ft", lim).startswith("Front yard = 26'-0 1/8\"")


def test_an_equal_pair_is_one_number_in_both_columns_of_the_workbook():
    """Skeptics, 2026-12-02: R-1a's rear yard 30.552716 on a 122.210863 ft lot (a pass, equal to the checker) read
    "≥ 30'-6 3/4"" beside "30'-6 5/8"": the limit text and the value were two numbers the workbook re-rounded apart."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    check = "rear_yard >= max(min(0.25 * lot_depth, 50), 20)"
    limit, proposed, _ = report.limit_and_proposed(check, {"rear_yard": 30.552716, "lot_depth": 122.210863}, MEASURE_KINDS, {})
    assert limit == f"≥ {proposed}"
    assert plain.limit(limit, "ft", None, proposed)[2:] == plain.proposed(proposed, "ft", limit)


def test_an_exactly_equal_pass_and_one_equal_to_a_limit_it_also_misses_read_true():
    """Skeptic round 2: a rear yard exactly at 0.25 x 134.3807873141586 read "≥ 33'-7 1/4"" beside "33'-7 1/8"";
    a front yard of 15.0045 against "≥ 15.0046 or (lot width ≥ 50 and ≥ 15.0045)" read both ways as missed."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    depth = 134.3807873141586
    check = "rear_yard >= max(min(0.25 * lot_depth, 50), 20)"
    limit, proposed, _ = report.limit_and_proposed(check, {"rear_yard": 0.25 * depth, "lot_depth": depth}, MEASURE_KINDS, {})
    assert plain.limit(limit, "ft", None, proposed)[2:] == plain.proposed(proposed, "ft", limit)
    lim, value = "front_yard ≥ 15.0046 or lot_width ≥ 50; front_yard ≥ 15.0045", "front_yard = 15.0045; lot_width = 60"
    said = plain.proposed(value, "ft", lim)
    assert "Front yard = 15.0045 ft" in said and "≥ 15.0045 ft" in plain.limit(lim, "ft", None, value), (said, plain.limit(lim, "ft", None, value))


def test_several_limits_keep_the_law_s_limit_and_round_the_value_the_cautious_way():
    """Skeptic round 3: R-1b's height-bonus row at 34.994 ft read "building_height ≤ 34.99" (the value's text for the
    law's 35) and a fail's limit, 30.5017529 ft, read "≥ 30'-6"" in the workbook (from a nearest 2 decimals)."""
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, _ = report.limit_and_proposed("building_height <= 35 or front_yard >= 30",
                                                   {"building_height": 34.994, "front_yard": 31.0}, MEASURE_KINDS, {})
    assert "building_height ≤ 35" in limit and "building_height = 34.994" in proposed, (limit, proposed)   # never 35
    limit, proposed, _ = report.limit_and_proposed("rear_yard >= 0.25 * lot_depth", {"rear_yard": 30.0, "lot_depth": 122.0070116},
                                                   MEASURE_KINDS, {})
    assert limit == "≥ 30.501753", limit


def test_a_limit_from_a_fraction_reads_exactly_in_feet_and_inches():
    """The coordinator, 2026-12-02: 2/3 of 52 ft, written 34.666667 to within the checker's equality, reads 34'-8" in
    the workbook (never 34'-8 1/8"); a limit 0.5e-6 ft off an eighth stays cautious."""
    from project_report import plain
    assert plain.limit("≥ 34.666667", "ft", None, 30.0) == "≥ 34'-8\""
    assert plain.limit("front_yard_eaves ≥ 34.666667", "ft", None, "front_yard_eaves = 30") == "Front yard eaves ≥ 34'-8\""
    assert plain.proposed(34.6666, "ft", "≥ 34.666667") == "34'-7 7/8\""          # a fail still reads short
    assert plain.limit("≥ 34.6666685", "ft", None, 30.0) == "≥ 34'-8 1/8\""        # not within: rounded up, as ever


def test_a_pass_near_but_not_at_its_limit_is_never_written_as_the_limit():
    """Skeptic round 3: R-1a's height row, a front yard of 25.371302 ft against a raised minimum of 25.37, read both
    "25.37" and then "Front yard = 25'-4 1/2"" beside "≥ 25'-4 1/2"" (the cautious figure is below 25'-4 1/2")."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, _ = report.limit_and_proposed("front_yard >= 25.37 and building_height <= 35",
                                                   {"front_yard": 25.371302, "building_height": 30.0}, MEASURE_KINDS, {})
    assert "front_yard ≥ 25.37;" in limit + ";" and "front_yard = 25.371;" in proposed, (limit, proposed)
    assert "Front yard = 25'-4 1/2\"" not in plain.proposed(proposed, "ft", limit), plain.proposed(proposed, "ft", limit)


def test_round_4_a_snapped_limit_a_strict_equal_fail_and_a_range_each_read_the_right_way_round():
    """Skeptic round 4: (1) a rear yard exactly at a quarter of a 100'-1" lot read "≥ 25'-0 1/4"" beside "25'-0 1/8""
    (the limit snapped onto an eighth, the value not); (2) "> 11.009239" beside 11.00923919, a strict fail equal to the
    checker, read as met; (3) 8.0025 against ≤ 8.00305 and ≥ 8.003 read "8.003", a fail read as met."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    depth = 1201 / 12
    limit, proposed, _ = report.limit_and_proposed("rear_yard >= max(min(0.25 * lot_depth, 50), 20)",
                                                   {"rear_yard": 0.25 * depth, "lot_depth": depth}, MEASURE_KINDS, {})
    assert plain.limit(limit, "ft", None, proposed)[2:] == plain.proposed(proposed, "ft", limit), (limit, proposed)
    limit, proposed, _ = report.limit_and_proposed("rear_yard < 40 / 3", {"rear_yard": 13.333333}, MEASURE_KINDS, {})
    assert plain.limit(limit, "ft", None, proposed)[2:] == plain.proposed(proposed, "ft", limit), (limit, proposed)
    limit, proposed, _ = report.limit_and_proposed("rear_yard > 11.0092394", {"rear_yard": 11.00923919}, MEASURE_KINDS, {})
    assert limit[2:] == str(proposed), (limit, proposed)
    limit, proposed, _ = report.limit_and_proposed("front_yard <= 8.00305 and front_yard >= 8.003",
                                                   {"front_yard": 8.0025}, MEASURE_KINDS, {})
    assert float(proposed) < 8.003, (limit, proposed)


def test_round_5_a_fail_within_a_millionth_of_its_limit_never_reads_as_met_in_the_workbook():
    """Skeptic round 5: plain._plan read "equal" from a tolerance on the texts, so a fail within the equality band of
    the texts (not of the checker) was written as the limit: side_yard_larger 9.9999988 against ≥ 10 read "≥ 10'-0"" /
    "= 10'-0""; a rear yard of 22.4999992 against 0.25 × 90.0000016 read "≥ 22'-6"" / "22'-6"."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    from rule_format import formula
    cases = [("side_yard_smaller >= 5 and side_yard_larger >= 10", {"side_yard_smaller": 6.0, "side_yard_larger": 9.9999988}),
             ("lot_area >= 20000 and lot_width >= 100", {"lot_area": 30000.0, "lot_width": 99.9999986}),
             ("rear_yard >= max(min(0.25 * lot_depth, 50), 20)", {"rear_yard": 22.4999992, "lot_depth": 90.0000016})]
    for check, values in cases:
        assert formula.evaluate(check, values, MEASURE_KINDS) is False
        limit, proposed, unit = report.limit_and_proposed(check, values, MEASURE_KINDS, {})
        said_limit, said = plain.limit(limit, "ft", None, proposed), plain.proposed(proposed, "ft", limit)
        assert "10'-0\"" not in str(said) and "100'-0\"" not in str(said) and "22'-6\"" != str(said), (said_limit, said)


def test_round_5_a_pass_a_hair_apart_from_its_limit_reads_as_met():
    """Skeptic A round 5: 42.4251699 against ≥ 42.42516875 (apart to the checker) took figures.meeting's tolerance
    shortcut: "42'-5"" beside "≥ 42'-5 1/8"", a pass read as a fail."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, _ = report.limit_and_proposed("rear_yard >= 42.42516875", {"rear_yard": 42.4251699}, MEASURE_KINDS, {})
    said, need = plain.proposed(proposed, "ft", limit), plain.limit(limit, "ft", None, proposed)
    assert (need, said) == ("≥ 42.425169 ft", "42.4251699 ft"), (need, said)      # was 42'-5" beside ≥ 42'-5 1/8"


def test_round_6_equal_to_the_checker_is_decided_by_the_checker_never_the_float_limit():
    """Skeptic B round 6: 0.25 × 100.04166226666666 has more digits than a float holds; a rear yard exactly a millionth
    under the exact limit (equal to the checker: a pass) read "≥ 25.010416" beside 25.010414566666665, and one just
    over a millionth above another limit (not equal) was written as the limit, rounded up 1/20 in."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    check = "rear_yard >= max(min(0.25 * lot_depth, 50), 20)"
    limit, proposed, _ = report.limit_and_proposed(check, {"lot_depth": 100.04166226666666,
                                                           "rear_yard": 25.010414566666665}, MEASURE_KINDS, {})
    assert limit[2:] == str(proposed), (limit, proposed)                         # equal: one number
    assert plain.limit(limit, "ft", None, proposed)[2:] == plain.proposed(proposed, "ft", limit)
    check = "rear_yard >= max(min(0.15 * lot_depth, 20), 10)"
    limit, proposed, _ = report.limit_and_proposed(check, {"lot_depth": 67.95833423333333, "rear_yard": 10.193751135},
                                                   MEASURE_KINDS, {})
    assert proposed == 10.193751135, (limit, proposed)                            # apart: the value as it is


def test_round_6_a_value_equal_to_one_limit_beside_a_strict_one_prints_both_unsnapped():
    """Skeptic B round 6: ≥ a limit it equals and > one a hair under, in exact decimals: the value printed as the limit
    snapped onto an eighth (19.791666667) beside the limit's own text (19.791667), a pass read as a fail."""
    from project_report import plain
    limit = "front_yard ≥ 19.791667; front_yard > 19.7916657; side_yard_larger ≥ 10"
    value = "front_yard = 19.791667; side_yard_larger = 12"
    need, said = plain.limit(limit, "ft", None, value), plain.proposed(value, "ft", limit)
    assert "Front yard ≥ 19.791667 ft" in need and "Front yard = 19.791667 ft" in said, (need, said)


def test_round_6_a_value_equal_to_a_snapped_limit_beside_a_strict_one_reads_met():
    """Skeptic A round 6: equal to 2/3 × 52 (snapped onto 34'-8") and > 34.666, in exact decimals, the value printed as
    the snapped 34.666666667 beside the limit's 34.666667: a pass read as a fail. Mirrored for at-most."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    for check, values, said in [
            ("front_yard >= 2 / 3 * lot_width and front_yard > 34.666 and building_height <= 35",
             {"front_yard": 34.6666668, "lot_width": 52.0, "building_height": 30.0}, "Front yard = 34.666667 ft"),
            ("building_height <= 0.5 * lot_width and building_height < 30.021 and front_yard >= 5",
             {"building_height": 30.0208332, "lot_width": 60.0416664, "front_yard": 30.0}, "Building height = 30.020833 ft")]:
        limit, proposed, _ = report.limit_and_proposed(check, values, MEASURE_KINDS, {})
        assert said in plain.proposed(proposed, "ft", limit), (plain.limit(limit, "ft", None, proposed),
                                                              plain.proposed(proposed, "ft", limit))


def test_round_7_a_pass_the_checker_tells_apart_is_never_written_as_one_number():
    """Skeptic B round 7: a rear yard 1.0000000025e-6 under 0.25 × 138.66666626666665 (a pass, not equal to the checker)
    took the float shortcut in meeting_decimals and was written as one number, then 34'-7 7/8" beside ≤ 34'-7 7/8"."""
    from project_report import plain
    from rule_format.rulebook import MEASURE_KINDS
    values = {"lot_depth": 138.66666626666665, "rear_yard": 34.66666556666666, "front_yard": 12.0}
    limit, proposed, _ = report.limit_and_proposed("rear_yard <= 0.25 * lot_depth and front_yard >= 10", values,
                                                   MEASURE_KINDS, {})
    assert "Rear yard = 34'-7 7/8\"" not in plain.proposed(proposed, "ft", limit), (limit, proposed)


def test_round_7_a_strict_limit_failed_by_equality_keeps_its_own_text():
    """Skeptic A round 7: rear_yard 37.072501 against ≤ 37.07249967 and < 0.15 × 247.15 (37.0725, failed by equality)
    wrote "rear_yard < 37.073", the value's text, kinder than the law's limit by 0.0005 ft."""
    from rule_format.rulebook import MEASURE_KINDS
    limit, proposed, _ = report.limit_and_proposed(
        "rear_yard <= 37.07249967 and rear_yard < 0.15 * lot_depth and side_yard_larger >= 10",
        {"rear_yard": 37.072501, "lot_depth": 247.15, "side_yard_larger": 12.0}, MEASURE_KINDS, {})
    assert "rear_yard < 37.0725" in limit, (limit, proposed)
