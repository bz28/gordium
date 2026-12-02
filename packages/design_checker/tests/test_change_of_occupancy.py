"""A change of occupancy (EBCNYS Chapter 10; docs/decisions/2026-11-29_ny_existing_building_code.md, part d2): Table
1011.5's categories read from the rows the rulebook quotes, which way a stated change goes, and the guard lifted where
Chapter 10 makes the Building Code the law (design_checker/change_of_occupancy.py, existing_work.py). Never a false
pass: a lifted answer is never kinder than the new building's, and nothing lifts on a fact not stated."""

import pytest

from design_checker import change_of_occupancy as change
from design_checker import code_scope, existing_work, present
from rule_format.rulebook import REPO, load

EBC = REPO / "regulations/jurisdictions/new_york/new_york_state_existing_building/5_building_code_rules/drafted/general.yaml"
BC = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general.yaml"


def test_the_table_is_the_rows_the_rulebook_quotes_from_the_book():
    """TABLE_1011_5 is word for word the rulebook's quote of Table 1011.5's rows (p.75 lines 35-39), which
    `python -m rule_format` checks against the book: no category is typed by hand."""
    [rule] = [r for r in load(EBC)["rules"] if r["id"] == "general.ebc_1011_5_1_means_egress_higher_hazard"]
    [src] = [s for s in rule["sources"] if s["page"] == change.TABLE_PAGE and s["lines"] == list(change.TABLE_LINES)]
    assert src["quote"] == " ".join(change.TABLE_1011_5)


def test_every_group_has_its_category_and_r4_both_of_its_conditions():
    assert set(change.CATEGORIES) == set(code_scope.GROUPS)
    assert change.CATEGORIES["H-3"] == {1} and change.CATEGORIES["I-4"] == {2} and change.CATEGORIES["A-5"] == {3}
    assert change.CATEGORIES["B"] == {4} and change.CATEGORIES["S-1"] == {4} and change.CATEGORIES["U"] == {5}
    assert change.CATEGORIES["R-4"] == {3, 4}          # Condition 2 and Condition 1: the condition isn't stated


@pytest.mark.parametrize("before, after, way, whole", [
    (["B"], ["A-3"], "higher", True),                  # 4 to 3
    (["S-1"], ["M"], "higher", True),
    (["B"], ["R-3"], "equal_or_lower", True),          # 4 to 4: 288 Linwood
    (["I-2"], ["R-2"], "equal_or_lower", True),        # 2 to 3
    (["S-1"], ["F-2", "M", "U"], "mixed", True),       # 422 Auburn: F-2 and U lower, M higher
    (["M", "R-3"], ["F-1", "R-3"], "equal_or_lower", False),   # 385 Rhode Island: R-3 kept
    (["R-4"], ["R-2"], "mixed", True),                 # R-4's condition unknown: 3 or 4 to 3
    (["R-4"], ["B"], "equal_or_lower", True),          # 3 or 4 to 4
    (["B"], ["R-4"], "mixed", True),                   # 4 to 3 or 4
    ([], ["B"], None, False), (["X"], ["B"], None, False), (["B"], None, None, False)])
def test_which_way_a_change_goes(before, after, way, whole):
    assert change.direction(before, after) == way
    assert change.whole(before, after) is whole


def test_the_hazard_measures_and_who_answers_them():
    m = code_scope.building_measures({"previous_occupancy_groups": ["B"], "occupancy_groups": ["A-3"]})
    assert m["egress_hazard_higher_possible"] is True and m["egress_hazard_equal_or_lower_possible"] is False
    m = code_scope.building_measures({"previous_occupancy_groups": ["S-1"], "occupancy_groups": ["F-2", "M"]})
    assert m["egress_hazard_higher_possible"] is True and m["egress_hazard_equal_or_lower_possible"] is True
    m = code_scope.building_measures({"occupancy_groups": ["A-3"]})
    assert "egress_hazard_higher_possible" not in m                    # not stated: unknown, its flags show
    assert code_scope.field_of("egress_hazard_higher_possible", m) == "building.previous_occupancy_groups"
    assert code_scope.field_of("egress_hazard_higher_possible", {}) == "building.occupancy_groups"


def test_the_walk_covers_every_building_code_chapter_10_rule_once():
    """The Chapter 10 walk names every measured rule of the Building Code's Chapter 10 exactly once, each fail either
    standing in a change to a higher hazard or naming the exceptions that may accept it."""
    walked = [r["id"] for r in load(existing_work.CHAPTER_10_RECORDS)["rules"]]
    rules = [r["id"] for r in load(BC)["rules"] if r["kind"] == "rule"
             and r["id"].startswith(("general.bc_10", "general.bc_table_10"))]
    assert sorted(walked) == sorted(rules) and len(set(walked)) == len(walked)
    for r in load(existing_work.CHAPTER_10_RECORDS)["rules"]:
        assert r["higher"] in ("stands", "review") and r["why"].strip() and r["quote"].strip(), r["id"]
        assert r["ebcnys"] and (r["higher"] == "stands") == (r["ebcnys"] == ["1011.5.1"]), r["id"]


# ---- the guard lifted, on a made-up law of three Chapter 10 rules and one other -------------------------------------
LOOSE, TIGHT, EXC, OTHER = ("general.bc_1017_2_travel_distance", "general.bc_table_1006_2_1_r2",
                            "general.bc_1020_5_dead_end", "general.bc_903_2_8_group_r_sprinklers")
LAW = {"scope": "building_code", "rules": [{"id": r, "kind": "rule", "title": r} for r in (LOOSE, TIGHT, EXC, OTHER)]}
WORK = {"existing_building_work": True, "existing_building_method": "work_area", "change_of_occupancy": True,
        "occupancy_groups": ["R-2"]}


def _item(rule, status):
    return {"id": f"{rule}@{status}", "rule": rule, "status": status, "mark": present.MARK[status],
            "reason": "BCNYS words", "detail": {"line": "BCNYS words"}}


def _run(given, values=None):
    items = [_item(r, s) for r in (LOOSE, TIGHT, EXC, OTHER) for s in (present.COMPLIES, present.FAILS)]
    rows = [{"rule": r, "outcome": o, "reason": "r", "line": "l"} for r in (LOOSE, TIGHT, EXC, OTHER)
            for o in ("pass", "fail")]
    results = {r: "fail" for r in (LOOSE, TIGHT, EXC, OTHER)}
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    return existing_work.apply(LAW, items, rows, results, given, own, values), rows, results


def _status(out):
    return {i["id"]: i["status"] for i in out if i.get("rule")}


def test_a_change_to_a_higher_hazard_lets_the_building_code_stand_where_chapter_10_says():
    """B (4) to R-2 (3), every part changed: a pass of a rule the Existing Building Code is never stricter on stands
    (1011.5.1 asks the Building Code), saying why; a pass it can be stricter on (804.6.1.1) still needs review; a fail
    no exception reaches stands; a dead end's fail needs review (exception 6: 804.8); a rule outside the Building Code's
    Chapter 10 is guarded as before."""
    out, rows, results = _run({**WORK, "previous_occupancy_groups": ["B"]})
    s = _status(out)
    assert s[f"{LOOSE}@{present.COMPLIES}"] == present.COMPLIES and s[f"{LOOSE}@{present.FAILS}"] == present.FAILS
    assert s[f"{TIGHT}@{present.COMPLIES}"] == present.REVIEW and s[f"{TIGHT}@{present.FAILS}"] == present.FAILS
    assert s[f"{EXC}@{present.COMPLIES}"] == present.COMPLIES and s[f"{EXC}@{present.FAILS}"] == present.REVIEW
    assert s[f"{OTHER}@{present.COMPLIES}"] == present.REVIEW and s[f"{OTHER}@{present.FAILS}"] == present.REVIEW
    kept = next(i for i in out if i["id"] == f"{LOOSE}@{present.COMPLIES}")
    assert "1011.5.1" in kept["reason"] and "B (category 4) to R-2 (category 3)" in kept["reason"]
    assert "704.1" in kept["reason"]
    dead = next(i for i in out if i["id"] == f"{EXC}@{present.FAILS}")
    assert "804.8" in dead["reason"]
    assert results == {LOOSE: "fail", TIGHT: "fail", EXC: "needs_review", OTHER: "needs_review"}
    assert {(r["rule"], r["outcome"]) for r in rows} >= {(LOOSE, "pass"), (LOOSE, "fail"), (TIGHT, "fail")}
    assert "1011.5.1" in out[0]["reason"] and out[0]["id"] == existing_work.GOVERNS_ID


@pytest.mark.parametrize("before", [["R-1"], ["I-2"], ["S-1", "B"]])
def test_an_equal_or_lower_change_keeps_the_never_stricter_passes_and_reviews_every_fail(before):
    """R-1 (3) to R-2 (3), I-2 (2) to R-2 (3): 1011.5.2 holds newly built elements to the Building Code and existing ones
    to 905 (804), which asks no more on a never-stricter subject, so those passes stand; a fail may be an existing
    element 905 accepts: it needs review, saying so. S-1 and B (4) to R-2 (3) is wholly higher."""
    out, _, results = _run({**WORK, "previous_occupancy_groups": before})
    s = _status(out)
    higher = before == ["S-1", "B"]
    assert s[f"{LOOSE}@{present.COMPLIES}"] == present.COMPLIES
    assert s[f"{LOOSE}@{present.FAILS}"] == (present.FAILS if higher else present.REVIEW)
    assert s[f"{TIGHT}@{present.COMPLIES}"] == present.REVIEW
    if not higher:
        fail = next(i for i in out if i["id"] == f"{LOOSE}@{present.FAILS}")
        assert "905" in fail["reason"] and "1011.5.2" in fail["reason"]
        assert results[LOOSE] == "needs_review"


@pytest.mark.parametrize("given, values", [
    ({**WORK}, None),                                                       # the groups before not stated
    ({**WORK, "previous_occupancy_groups": ["R-2"]}, None),                 # shared: a part may keep its group
    ({**WORK, "previous_occupancy_groups": ["R-2", "B"]}, None),            # shared too
    ({**WORK, "previous_occupancy_groups": ["B"], "change_of_occupancy": None}, None),
    ({**WORK, "previous_occupancy_groups": ["B"], "change_of_occupancy": False}, None),
    ({**WORK, "previous_occupancy_groups": ["B"], "existing_building_method": "prescriptive"}, None),
    ({**WORK, "previous_occupancy_groups": ["B"], "existing_building_method": "performance"}, None),
    ({**{k: v for k, v in WORK.items() if k != "existing_building_method"}, "previous_occupancy_groups": ["B"]}, None),
    ({**WORK, "previous_occupancy_groups": "garage"}, None),                # a word that isn't a group
    ({**WORK, "previous_occupancy_groups": ["B"]}, {"previous_occupancy_groups": ["R-2"]}),   # two ways: neither
    ({**WORK, "previous_occupancy_groups": ["B"]}, {"occupancy_groups": ["B"]}),              # two ways: neither
    # review round 1: the method two ways (the block's work area, the values' performance) is neither, so no lift
    ({**WORK, "previous_occupancy_groups": ["B"]}, {"existing_building_method": "performance"}),
    ({**WORK, "previous_occupancy_groups": ["B"]}, {"existing_building_method": "prescriptive"}),
    ({**{k: v for k, v in WORK.items() if k != "occupancy_groups"}, "previous_occupancy_groups": ["B"]}, None)])
def test_nothing_lifts_where_the_change_isnt_stated_whole_and_read(given, values):
    """Missing data (principle 4): every pass and fail of the Building Code needs review, as before part d2."""
    out, _, results = _run({k: v for k, v in given.items() if v is not None}, values)
    assert not {st for i, st in _status(out).items()} - {present.REVIEW}
    assert set(results.values()) == {"needs_review"}


def test_the_groups_are_asked_only_where_they_would_change_a_row():
    out, _, _ = _run({**WORK})
    [ask] = [i for i in out if i["id"] == existing_work.CH10_ASK_ID]
    assert ask["causes"][0]["field"] == "building.previous_occupancy_groups"
    assert "aren't stated" in ask["reason"]
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    flags_only = existing_work.apply(LAW, [_item(OTHER, present.FAILS)], [], {}, dict(WORK), own)
    assert not [i for i in flags_only if i["id"] == existing_work.CH10_ASK_ID]
    stated, _, _ = _run({**WORK, "previous_occupancy_groups": ["B"]})
    assert not [i for i in stated if i["id"] == existing_work.CH10_ASK_ID]


def test_stating_the_groups_before_is_a_sign_of_existing_work():
    """A project stated new beside the groups before a change is read as neither (the guard's question shows)."""
    out, _, _ = _run({"existing_building_work": False, "previous_occupancy_groups": ["B"],
                      "occupancy_groups": ["R-2"]})
    assert out[0]["id"] == existing_work.QUESTION_ID


@pytest.mark.parametrize("before", [["B"], ["R-1"], ["I-2"], ["S-1"], ["H-2"], ["U"], ["R-4"], ["A-3", "B"]])
def test_no_lifted_answer_is_ever_kinder_than_the_new_buildings(before):
    """Over every direction: each answer is the new building's own or needs review, never a fail turned to a pass."""
    base, _, _ = _run({"existing_building_work": False})
    out, _, _ = _run({**WORK, "previous_occupancy_groups": before})
    b, o = _status(base), _status(out)
    assert set(b) == set(o)
    for k in b:
        assert o[k] in (b[k], present.REVIEW), (k, b[k], o[k])


def test_the_governs_line_names_the_sections_of_the_way_the_change_goes():
    """A mixed change names both sections whole (review: a cut phrase read "1011.5.1 for the parts going to a higher
    hazard)"); an upward one says its fails stand, an equal or lower one doesn't."""
    for before, sections, fails in ((["S-1"], "(1011.5.1 and 1011.5.2)", False), (["B"], "(1011.5.1)", True),
                                    (["I-2"], "(1011.5.2)", False)):
        out, _, _ = _run({**WORK, "occupancy_groups": ["R-2", "F-2"] if before == ["S-1"] else ["R-2"],
                          "previous_occupancy_groups": before})
        gov = out[0]["reason"]
        assert sections in gov and ("so do the fails" in gov) is fails, (before, gov)
        # review round 1: never "every pass and fail needs review" flatly beside the rows that stand
        assert existing_work.LIFTED_REVIEW in gov, gov


def _book_text():
    """The Existing Building Code's whole text from the code cache, its printed lines joined with one space (and a word
    hyphenated across a line joined back), or None where the cache doesn't have it (CI)."""
    import json
    from rule_format.rulebook import cached_text
    entry = load(REPO / "regulations/jurisdictions/new_york/new_york_state_existing_building/1_source_documents/"
                 "sources.yaml")["documents"][0]
    path = cached_text(entry)
    if not path.exists():
        return None
    with path.open(encoding="utf-8") as f:
        next(f)
        text = " ".join(json.loads(line)["text"] for line in f)
    return text, text.replace("- ", "")


def test_the_never_stricter_verdicts_the_lift_rests_on_quote_the_book():
    """Review round 1 of part d2: a not_stricter verdict of part b's walk now lets a Chapter 10 pass stand, so each such
    rule's quote (its parts split at " / " and "...", each less its section in brackets) is the book's own words, checked against
    the whole text where the code cache has it."""
    import re
    header = existing_work.RECORDS.read_text(encoding="utf-8").split("\nrules:")[0]
    assert "never a status" not in header and "bcnys_rules_chapter_10.yaml" in header   # it says its verdicts now decide
    book = _book_text()
    if book is None:
        pytest.skip("the Existing Building Code's text is not in the code cache here")
    walk = {r["id"]: r for r in load(existing_work.RECORDS)["rules"]}
    lifted = [rid for rid in existing_work.chapter_10() if walk[rid]["verdict"] == "not_stricter"]
    assert len(lifted) > 30
    for rid in lifted:
        for part in re.split(r" / | \.\.\. ", walk[rid]["quote"]):
            # its section as cited, last, in brackets that may hold brackets of their own ("(Tables 804.5.1.1(1) and (2))")
            words = re.sub(r"\s*\((?:Tables? |[A-Z]{0,2})\d(?:[^()]|\([^()]*\))*\)\s*$", "", part).strip()
            assert words in book[0] or words in book[1], (rid, words)


@pytest.mark.parametrize("given, field, words", [
    ({**{k: v for k, v in WORK.items() if k != "occupancy_groups"}, "previous_occupancy_groups": ["B"]},
     ["building.occupancy_groups"], "the groups after it aren't stated"),
    ({**WORK}, ["building.previous_occupancy_groups"], "the groups before it aren't stated"),
    ({**WORK, "previous_occupancy_groups": "garage"}, ["building.previous_occupancy_groups"],
     "the groups before it can't be read"),
    ({**{k: v for k, v in WORK.items() if k != "occupancy_groups"}},
     ["building.previous_occupancy_groups", "building.occupancy_groups"], "the groups after it aren't stated")])
def test_the_ask_points_at_the_groups_it_waits_on_and_never_says_not_stated_to_words_typed(given, field, words):
    """Review round 1 of part d2: the ask's causes are the facts it waits on (the groups after the change too, never only
    the groups before), and groups typed in words Gordium can't read are said so, never "aren't stated"."""
    out, _, _ = _run(given)
    [ask] = [i for i in out if i["id"] == existing_work.CH10_ASK_ID]
    assert [c["field"] for c in ask["causes"]] == field
    assert words in ask["reason"], ask["reason"]
    if "can't be read" in words:
        assert "before it aren't stated" not in ask["reason"]


# ---- part d3: a change of part of a building, from the rooms marked with the group they had --------------------------
INTERIOR = {"rooms": [{"id": "a", "level": "L1", "previous_occupancy_group": "B"},
                      {"id": "b", "level": "L1", "previous_occupancy_group": "B"},
                      {"id": "c", "level": "L1"},                                     # not marked: not known changed
                      {"id": "d", "level": "L2", "previous_occupancy_group": "R-2"},  # a group the building still has
                      {"id": "e", "level": "L3", "previous_occupancy_group": "S-1"},
                      {"id": "f", "level": "L3", "previous_occupancy_group": "office"}],   # not a group
            "doors": [{"id": "ab", "sides": ["a", "b"]}, {"id": "bc", "sides": ["b", "c"]}, {"id": "out", "sides": ["a", "outside"]},
                      {"id": "none", "sides": []}, {"id": "one", "sides": ["a"]}, {"id": "dark", "sides": ["a", "u"]},
                      {"id": "typo", "sides": ["a", "zz"]}],
            "passages": [{"rooms": ["b", "c"]}]}


def test_the_rooms_marked_changed_and_the_parts_they_make():
    changed, unread = existing_work.rooms_changed(INTERIOR, ["R-2"])
    assert changed == {"a": ("B", "higher"), "b": ("B", "higher"), "e": ("S-1", "higher")} and unread == ["f"]
    assert existing_work.part_rooms("space", "a", INTERIOR) == {"a"}
    assert existing_work.part_rooms("space", "b (corridor)", INTERIOR) == {"b", "c"}     # joined with no wall
    assert existing_work.part_rooms("means_of_egress_door", "ab", INTERIOR) == {"a", "b"}
    assert existing_work.part_rooms("means_of_egress_door", "out", INTERIOR) == {"a"}
    assert existing_work.part_rooms("means_of_egress_door", "none", INTERIOR) is None
    # review round 1: a side that is no room and not outside (an enclosed space with no room drawn, an id that is no
    # room's), or a list of one, is not known: never a door read as wholly in the changed part
    dark = {**INTERIOR, "unknown_spaces": [{"id": "u", "name": "a closet"}]}
    for door in ("one", "dark", "typo"):
        assert existing_work.part_rooms("means_of_egress_door", door, dark) is None, door
    assert existing_work.part_rooms("story", "L1", INTERIOR) == {"a", "b", "c"}
    assert existing_work.part_rooms("story", "L9", INTERIOR) is None
    assert existing_work.part_rooms("stair", "s", INTERIOR) is None                    # not read for this yet
    assert existing_work.part_rooms("story", "L1", {**INTERIOR, "unknown_spaces": [{"id": "u"}]}) is None
    lift = existing_work.rooms_lift({"before": None, "after": ["R-2"]}, INTERIOR)
    assert existing_work.part_lift(lift, "space", "a", INTERIOR)["way"] == "higher"
    assert existing_work.part_lift(lift, "means_of_egress_door", "ab", INTERIOR) is not None
    for kind, pid in (("space", "b"), ("means_of_egress_door", "bc"), ("story", "L1"), ("story", "L3"),
                      ("space", "d"), ("stair", "s")):
        assert existing_work.part_lift(lift, kind, pid, INTERIOR) is None, (kind, pid)
    # the building's groups before stated: a room's group not among them isn't counted
    lift = existing_work.rooms_lift({"before": ["B", "R-2"], "after": ["R-2"]}, INTERIOR)
    assert set(lift["rooms"]) == {"a", "b"}


def test_a_change_of_part_lifts_only_its_rooms_rows_and_its_rules_answer_follows_its_rows():
    """Rows of a part every room of which changed stand as Chapter 10 says; any other row keeps the guard; the rule's
    whole answer is its rows' as they now are, never a pass a guarded row underlies."""
    law = {"scope": "building_code", "rules": [{"id": LOOSE, "kind": "rule", "title": "Travel"}]}
    items = [{**_item(LOOSE, present.COMPLIES), "id": "x", "part": {"part": "space", "id": "a"}},
             {**_item(LOOSE, present.COMPLIES), "id": "y", "part": {"part": "space", "id": "c"}}]
    rows = [{"rule": LOOSE, "outcome": "pass", "part": "space", "id": "a", "reason": "r", "line": "l"},
            {"rule": LOOSE, "outcome": "pass", "part": "space", "id": "c", "reason": "r", "line": "l"}]
    results = {LOOSE: "pass"}
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    out = existing_work.apply(law, items, rows, results, dict(WORK), own, None, INTERIOR)
    s = {i["id"]: i["status"] for i in out if i.get("rule")}
    assert s == {"x": present.COMPLIES, "y": present.REVIEW}
    assert [r["outcome"] for r in rows] == ["pass", "needs_review"] and results[LOOSE] == "needs_review"
    assert "part of the building" in out[0]["reason"] and "3 rooms (a, b, e)" in out[0]["reason"]


def test_a_shared_group_asks_to_mark_the_rooms_that_change_on_the_rooms_in_the_work_area():
    """The groups before and after share R-2 and no room is marked: one line asks to mark the rooms whose use changes,
    its card on the rooms in the work area; a mark that can't be read is named; marked, no ask (the part lifts)."""
    from design_checker import ui_data
    rooms = [{"id": "a", "name": "Shop", "level": "L1", "in_work_area": True}, {"id": "b", "level": "L1"},
             {"id": "c", "name": "Flat", "level": "L2", "previous_occupancy_group": "garage"}]
    out, _, _ = _run({**WORK, "previous_occupancy_groups": ["B", "R-2"]})
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    items = [_item(LOOSE, present.COMPLIES)]
    out = existing_work.apply(LAW, items, [], {}, {**WORK, "previous_occupancy_groups": ["B", "R-2"]}, own, None,
                              {"rooms": rooms})
    [ask] = [i for i in out if i["id"] == existing_work.CH10_ASK_ID]
    [c] = ask["causes"]
    assert c["field"] == "rooms[].previous_occupancy_group" and c["elements"] == ["a"]
    assert "Flat can't be read" in ask["reason"] and "share R-2" in ask["reason"]
    [a] = ui_data.asks_of({**ask, "group": present.LAW_GROUP}, {"rule_kinds": {}})
    assert a["field"] == "rooms[].previous_occupancy_group" and a["headline"].startswith("On each room whose use")
    marked = [{**rooms[0], "previous_occupancy_group": "B"}] + rooms[1:]
    out = existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {},
                              {**WORK, "previous_occupancy_groups": ["B", "R-2"]}, own, None, {"rooms": marked})
    assert not [i for i in out if i["id"] == existing_work.CH10_ASK_ID]


def test_room_marks_that_contradict_a_whole_building_change_stop_that_reading():
    """Review round 1 of part d3: with the groups before [B] and after [R-2] (the whole building), a room marked R-2 (a
    group the building still has) or S-1 (not among the groups before) says the whole-building reading may be wrong:
    nothing lifts on it, and the line says why; the rooms marked consistently still lift on their own."""
    rooms = [{"id": "a", "name": "Office", "level": "L1", "previous_occupancy_group": "B"},
             {"id": "k", "name": "Flat", "level": "L2", "previous_occupancy_group": "R-2"},
             {"id": "s", "name": "Store", "level": "L2", "previous_occupancy_group": "S-1"}]
    building = {**WORK, "previous_occupancy_groups": ["B"]}
    lift = existing_work.chapter_10_lift(True, "work_area", building, None, {"rooms": rooms})
    assert set(lift["rooms"]) == {"a"}                              # the room-by-room reading, never the whole
    own = lambda i, n, st, r: {"id": i, "rule": None, "name": n, "status": st, "reason": r}   # noqa: E731
    items = [{**_item(LOOSE, present.FAILS), "id": "k1", "part": {"part": "space", "id": "k"}}]
    out = existing_work.apply(LAW, items, [], {}, building, own, None, {"rooms": rooms})
    assert next(i for i in out if i["id"] == "k1")["status"] == present.REVIEW
    gov = out[0]["reason"]
    assert "Flat is marked with a group the building still has" in gov
    assert "Store is marked with a group not among the building's groups before" in gov
    only = [r for r in rooms if r["id"] != "a"]                      # no room marked consistently: nothing lifts
    assert existing_work.chapter_10_lift(True, "work_area", building, None, {"rooms": only}) is None
    out = existing_work.apply(LAW, items, [], {}, building, own, None, {"rooms": only})
    assert existing_work.CH10_MARKS_DISAGREE in out[0]["reason"]


def test_a_room_id_that_isnt_text_never_crashes_the_check():
    """Review round 1 of part d3: a room whose id is a list crashed the governs line and the ask."""
    rooms = [{"id": "a", "level": "L1", "previous_occupancy_group": "B"}, {"id": ["x"], "level": "L2",
                                                                          "previous_occupancy_group": "garage"}]
    own = lambda i, n, st, r: {"id": i, "rule": None, "name": n, "status": st, "reason": r}   # noqa: E731
    for building in (dict(WORK), {**WORK, "previous_occupancy_groups": ["B", "R-2"]}):
        existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {}, building, own, None, {"rooms": rooms})
        existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {}, building, own, None,
                            {"rooms": [{**rooms[1], "previous_occupancy_group": "R-2"}]})


def test_the_ask_names_the_marks_it_sets_aside_and_why():
    """Review round 1 of part d3: a mark set aside (a group the building still has, one not among its groups before)
    is named with why, never "mark each room" to an architect who marked them."""
    rooms = [{"id": "a", "name": "Shop", "level": "L1", "previous_occupancy_group": "R-2"},
             {"id": "b", "name": "Office", "level": "L1", "previous_occupancy_group": "B"}]
    own = lambda i, n, st, r: {"id": i, "rule": None, "name": n, "status": st, "reason": r}   # noqa: E731
    out = existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {},
                              {**WORK, "previous_occupancy_groups": ["S-1", "R-2"]}, own, None, {"rooms": rooms})
    [ask] = [i for i in out if i["id"] == existing_work.CH10_ASK_ID]
    assert "Shop is marked with a group the building still has" in ask["reason"]
    assert "Office is marked with a group not among the building's groups before" in ask["reason"]


@pytest.mark.parametrize("before", [["B"], ["B", "R-2"], None])
def test_a_mark_or_a_name_that_isnt_text_never_crashes_the_check(before):
    """Review round 2 of part d3: a mark that is a list or a dict crashed the whole-building path too (set_aside), and a
    room named 101 the line naming it; now such a mark is unread (named, its parts guarded) and a name gives way to the
    room's id."""
    own = lambda i, n, st, r: {"id": i, "rule": None, "name": n, "status": st, "reason": r}   # noqa: E731
    building = {**WORK, **({"previous_occupancy_groups": before} if before else {})}
    for bad in (["B"], {"g": "B"}):
        rooms = [{"id": "a", "name": "Office", "level": "L1", "previous_occupancy_group": "B"},
                 {"id": "z", "name": "Odd", "level": "L2", "previous_occupancy_group": bad}]
        out = existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {}, building, own, None, {"rooms": rooms})
        assert "Odd can't be read" in " ".join(i["reason"] for i in out if not i.get("rule")), (before, bad)
    for name in (101, True, ["x"]):
        rooms = [{"id": "a", "name": name, "level": "L1", "previous_occupancy_group": "B"},
                 {"id": "k", "name": name, "level": "L2", "previous_occupancy_group": "R-2"}]
        existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {}, building, own, None, {"rooms": rooms})


def test_a_contradicted_whole_change_says_so_even_where_rooms_lift():
    """Review round 2 of part d3: groups [B] to [R-2] (a whole-building change) beside a room marked R-2 lifts only the
    room marked B, and the line says the whole change is contradicted and to correct it, never "of part of the building"
    as if stated so; an unreadable mark beside a whole change stops that reading too, and is named."""
    own = lambda i, n, st, r: {"id": i, "rule": None, "name": n, "status": st, "reason": r}   # noqa: E731
    building = {**WORK, "previous_occupancy_groups": ["B"]}
    rooms = [{"id": "a", "name": "Office", "level": "L1", "previous_occupancy_group": "B"},
             {"id": "k", "name": "Flat", "level": "L2", "previous_occupancy_group": "R-2"}]
    gov = existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {}, building, own, None, {"rooms": rooms})[0]
    assert "correct the groups or the marks" in gov["reason"] and "of part of the building" not in gov["reason"]
    assert "only 1 room (Office)" in gov["reason"]
    rooms[1]["previous_occupancy_group"] = "office"
    lift = existing_work.chapter_10_lift(True, "work_area", building, None, {"rooms": rooms})
    assert set(lift["rooms"]) == {"a"}
    gov = existing_work.apply(LAW, [_item(LOOSE, present.COMPLIES)], [], {}, building, own, None, {"rooms": rooms})[0]
    assert "Flat can't be read" in gov["reason"]


# ---- part d4: flights, openings, sleeping rooms and stair guards in a change of part of a building -------------------
TWELVE = REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json"


def _twelve():
    import json
    return json.loads(TWELVE.read_text(encoding="utf-8"))["interior"]


def test_the_twelve_unit_apartments_flights_stand_in_their_stair_rooms():
    """Worked by hand from the Revit model (test_data/.../twelve_unit_apartment): two stairs, each four flights over
    three levels, each flight with a mid-flight landing. Each lower flight stands in its stair's room on the lower
    level (its landing over that room), each upper flight in the stair's rooms on both levels it joins."""
    from model_measurement.interior.work_area import stair_rooms
    interior = _twelve()
    names = {r["id"]: r["name"] for r in interior["rooms"]}
    got = {k[-8:]: sorted(names[r] for r in v) for k, v in stair_rooms(interior).items()}
    assert got == {"0005b94e": ["STAIR 1 (S1-1)"], "0005b950": ["STAIR 1 (S1-1)", "STAIR 1 (S1-2)"],
                   "0005b9c0": ["STAIR 2 (S2-1)"], "0005b9c2": ["STAIR 2 (S2-1)", "STAIR 2 (S2-2)"],
                   "0005ba20": ["STAIR 1 (S1-2)"], "0005ba22": ["STAIR 1 (S1-2)", "STAIR 1 (S1-3)"],
                   "0005ba81": ["STAIR 2 (S2-2)"], "0005ba83": ["STAIR 2 (S2-2)", "STAIR 2 (S2-3)"]}


@pytest.mark.parametrize("levels, lifted", [
    ("all", 8),                         # every room changed: every flight
    ("first", 2),                       # the first level's rooms only: the two flights standing wholly on it
    ("none", 0)])
def test_a_flight_lifts_only_where_every_room_it_stands_in_changed(levels, lifted):
    interior = _twelve()
    first = interior["levels"][0]["id"]
    for r in interior["rooms"]:
        if levels == "all" or levels == "first" and r["level"] == first:
            r["previous_occupancy_group"] = "B"
    lift = existing_work.rooms_lift({"before": ["B", "R-2"], "after": ["R-2"]}, interior)
    from model_measurement.interior.work_area import stair_rooms
    flights = stair_rooms(interior)
    got = [s["id"] for s in interior["stairs"] if existing_work.part_lift(lift, "stair", s["id"], interior, flights)]
    assert len(got) == lifted, got


def test_openings_sleeping_rooms_and_stair_guards_map_to_their_rooms():
    interior = {**INTERIOR,
                "openings": [{"id": "w1", "room": "a"}, {"id": "w2", "room": "c"}, {"id": "w3", "room": "zz"},
                             {"id": "w4", "room": "a"}, {"id": "w4", "room": "b"}, {"id": "w5"}],
                "guards": [{"id": "g1", "stair": "s9"}, {"id": "g2", "walking_surface": [[0, 0, 9]]}]}
    assert existing_work.part_rooms("window", "w1", interior) == {"a"}
    assert existing_work.part_rooms("emergency_escape_opening", "w2", interior) == {"b", "c"}   # c joined to b
    for w in ("w3", "w4", "w5", "nope"):          # no room, an id given twice, no room given, not found
        assert existing_work.part_rooms("window", w, interior) is None, w
    assert existing_work.part_rooms("sleeping_room", "a", interior) == {"a"}
    assert existing_work.part_rooms("open_side", "g1", interior, {"s9": frozenset({"a", "b"})}) == {"a", "b"}
    assert existing_work.part_rooms("guard", "g1", interior, {}) is None            # its stair not found
    assert existing_work.part_rooms("guard", "g2", interior, {}) is None            # a guard at a landing: not read


def test_a_changed_parts_stair_and_window_rows_lift_as_chapter_10_says(monkeypatch):
    """A flight and a window wholly in rooms changed from B to R-2 (higher): the flight's never-stricter pass stands and
    its fail needs review (1011.5.1 exceptions 2 and 3: an existing stairway may stay with approval, a pitch that can't
    be reduced); the window's 1015.8 pass and fail both stand (no exception reaches window openings); a flight standing
    in an unchanged room keeps the guard."""
    riser, window = "general.bc_1011_5_2_riser_height", "general.bc_1015_8_window_openings"
    law = {"scope": "building_code", "rules": [{"id": riser, "kind": "rule", "title": "Risers"},
                                               {"id": window, "kind": "rule", "title": "Windows"}]}
    interior = {**INTERIOR, "openings": [{"id": "w1", "room": "a"}]}
    items = []
    for rule, kind, pid in ((riser, "stair", "s1"), (riser, "stair", "s2"), (window, "window", "w1")):
        for st in (present.COMPLIES, present.FAILS):
            items.append({**_item(rule, st), "id": f"{pid}@{st}", "part": {"part": kind, "id": pid}})
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    from model_measurement.interior import work_area
    monkeypatch.setattr(work_area, "stair_rooms", lambda _: {"s1": frozenset({"a", "b"}), "s2": frozenset({"a", "c"})})
    out = existing_work.apply(law, items, [], {}, dict(WORK), own, None, interior)
    s = {i["id"]: i["status"] for i in out if i.get("rule")}
    assert s == {"s1@complies": present.COMPLIES, "s1@does_not_comply": present.REVIEW,
                 "s2@complies": present.REVIEW, "s2@does_not_comply": present.REVIEW,
                 "w1@complies": present.COMPLIES, "w1@does_not_comply": present.FAILS}


@pytest.mark.parametrize("listed", [True, False])
def test_a_flight_over_no_room_on_its_own_story_never_reads_a_changed_room_below(listed):
    """Review round 1 of part d4 (two skeptics, the twelve-unit apartment): with Level 2's stair room not drawn (an
    enclosed space with no room, or just missing) and only Level 1's rooms marked changed, the flight up to Level 2 and
    the flight on Level 2 read the changed Level 1 stair room below and lifted. Each point is now read on its own
    story: those flights are left out, and only the two standing wholly on Level 1 lift."""
    from model_measurement.interior.work_area import stair_rooms
    interior = _twelve()
    first = interior["levels"][0]["id"]
    gone = next(r for r in interior["rooms"] if r["name"] == "STAIR 1 (S1-2)")
    interior["rooms"].remove(gone)
    if listed:
        interior["unknown_spaces"] = [{"id": gone["id"], "name": "stair shaft, Level 2"}]
    for r in interior["rooms"]:
        if r["level"] == first:
            r["previous_occupancy_group"] = "B"
    flights = stair_rooms(interior)
    lift = existing_work.rooms_lift({"before": ["B", "R-2"], "after": ["R-2"]}, interior)
    got = sorted(s["id"][-8:] for s in interior["stairs"]
                 if existing_work.part_lift(lift, "stair", s["id"], interior, flights))
    assert got == ["0005b94e", "0005b9c0"]
    assert not any(k.endswith(("0005b950", "0005ba20", "0005ba22")) for k in flights)


def test_a_basement_room_never_stands_in_for_a_ground_floor_stair_room_not_drawn():
    """The same round: Level 1's stair room not drawn, a changed room under it in a basement: the flights over it are
    left out, never read in the basement room."""
    from model_measurement.interior.work_area import stair_rooms
    interior = _twelve()
    gone = next(r for r in interior["rooms"] if r["name"] == "STAIR 1 (S1-1)")
    interior["rooms"].remove(gone)
    below = {**gone, "id": "basement", "name": "BASEMENT STORAGE", "floor_elevation": -10,
             "previous_occupancy_group": "B"}
    interior["rooms"].append(below)
    flights = stair_rooms(interior)
    assert not any(k.endswith(("0005b94e", "0005b950")) for k in flights)
    assert all("basement" not in v for v in flights.values())


def test_a_window_and_an_escape_opening_are_found_by_the_ids_their_rows_carry():
    """The same round: the Building Code's rows name a window "<id> (window)" and an escape opening "<id> (escape
    opening)" (egress._escape_openings): read without that reading, so a window's row can lift at all."""
    interior = {**INTERIOR, "openings": [{"id": "w1", "room": "a"}]}
    assert existing_work.part_rooms("window", "w1 (window)", interior) == {"a"}
    assert existing_work.part_rooms("emergency_escape_opening", "w1 (escape opening)", interior) == {"a"}


def test_a_story_with_nothing_drawn_still_bounds_its_flights():
    """Review round 2 of part d4 (two skeptics): a story with nothing drawn is in `all_levels` only (the Revit reader's
    `levels` are the stories rooms stand on); bounded by `levels` alone, flights reaching it read the changed stair room
    on the story below and lifted. With Level 2's rooms gone and Level 2 only in all_levels, Level 1 changed: only the
    two flights standing wholly on Level 1 lift."""
    from model_measurement.interior.work_area import stair_rooms
    interior = _twelve()
    first, second = interior["levels"][0], interior["levels"][1]
    interior["all_levels"] = [dict(lv) for lv in interior["levels"]]
    interior["levels"] = [lv for lv in interior["levels"] if lv["id"] != second["id"]]
    interior["rooms"] = [r for r in interior["rooms"] if r["level"] != second["id"]]
    for r in interior["rooms"]:
        if r["level"] == first["id"]:
            r["previous_occupancy_group"] = "B"
    flights = stair_rooms(interior)
    lift = existing_work.rooms_lift({"before": ["B", "R-2"], "after": ["R-2"]}, interior)
    got = sorted(s["id"][-8:] for s in interior["stairs"]
                 if existing_work.part_lift(lift, "stair", s["id"], interior, flights))
    assert got == ["0005b94e", "0005b9c0"]
    interior["all_levels"].append("not a level")                    # a level that can't be read: no flight known
    assert stair_rooms(interior) == {}
    # review round 3: without all_levels (an older host) or with it empty, a story with nothing drawn can't be told
    # from none: no flight known, never one read on the story below
    for missing in (None, []):
        bare = {**interior, "all_levels": missing} if missing is not None else             {k: v for k, v in interior.items() if k != "all_levels"}
        assert stair_rooms(bare) == {}, missing


def test_a_room_marked_with_its_group_before_a_change_is_a_sign_of_existing_work():
    """Merge train 6's review: the building's groups before a change of occupancy were a sign the work is on an
    existing building, a room's weren't, so Project work New beside a room marked Gordium: Previous occupancy group
    kept every pass. Now either is."""
    new = {"existing_building_work": False}
    marked = {"rooms": [{"id": "R1", "previous_occupancy_group": "B"}]}
    why = existing_work.new_but_existing(new, new, {}, marked)
    assert why and "a room is marked with its group before a change of occupancy" in why
    assert existing_work.new_but_existing(new, new, {}, {"rooms": [{"id": "R1"}]}) is None
    assert existing_work.new_but_existing({"existing_building_work": True}, {}, {}, marked) is None   # not said new
