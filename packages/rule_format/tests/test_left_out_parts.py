"""A part standing for the parts the model may leave out (rule_format.parts.LEFT_OUT, GOD-214: the escape openings of a
model that doesn't say its openings are all of them). Within none of the parts its rule sits in, it gives the rule one
row, in its own words, that needs review, never a pass or a fail, unless the rule doesn't apply to it wherever it sits;
the parts it may be within keep their own rows. Plain rows, no rulebook: the shapes alone."""

from rule_format import parts

WORDS = "the model may leave some out: review them"
ALLOWED = {"occupancy_group": {"R-3", "B"}}
RULE = {"id": "t.size", "kind": "rule", "for_each": "emergency_escape_opening", "within": "sleeping_room",
        "when_none": "not_applicable", "applies_when": 'occupancy_group in ["R-3"]',
        "check": "opening_net_clear_area >= 5.7"}
FLAT = {k: v for k, v in RULE.items() if k != "within"}


def _stand_in(**more):
    return {"id": "left out", "name": "Openings left out", "measures": {}, parts.LEFT_OUT: WORDS, **more}


def _rows(rule, openings, group="R-3", rooms=({"id": "b", "name": "Bedroom"},)):
    given = {"emergency_escape_opening": list(openings), "sleeping_room": [dict(r) for r in rooms]}
    return parts.rows(rule, given, {"occupancy_group": group}, ALLOWED)


def test_it_gives_one_review_in_its_words_and_the_rule_never_passes():
    good = {"id": "w", "within": "b", "measures": {"opening_net_clear_area": 6}}
    assert parts.rule_result(_rows(RULE, [good])) == "pass"
    rows = _rows(RULE, [good, _stand_in()])
    mine = [r for r in rows if r["id"] == "left out"]
    assert [(r["outcome"], r["reason"], r["within"]) for r in mine] == [("needs_review", WORDS, None)]
    assert parts.rule_result(rows) == "needs_review"
    # its own words, never "isn't within any sleeping room that was read" (a mistyped room's)
    assert "isn't within" not in repr(mine)


def test_it_never_passes_even_with_every_figure_given():
    """Within no room, it can't be held to a room's facts: a review even where its figures would pass."""
    rows = _rows(RULE, [_stand_in(measures={"opening_net_clear_area": 6})])
    assert [r["outcome"] for r in rows if r["id"] == "left out"] == ["needs_review"]
    rows = _rows(RULE, [_stand_in(measures={"opening_net_clear_area": 1})])
    assert [r["outcome"] for r in rows if r["id"] == "left out"] == ["needs_review"]     # nor a fail


def test_where_the_rule_doesnt_apply_it_is_not_applicable():
    rows = _rows(RULE, [_stand_in()], group="B")
    assert parts.rule_result(rows) == "not_applicable"
    assert [r["outcome"] for r in rows if r["id"] == "left out"] == ["not_applicable"]


def test_the_rooms_keep_their_own_rows():
    """A mistyped opening may be any room's, so no room is "none" beside it; the stand-in's one row already keeps the
    rule from passing, so a room with no opening sent keeps its own answer (its own rule, 1031.2, asks it for one)."""
    rooms = ({"id": "b", "name": "Bedroom"}, {"id": "c", "name": "Bedroom 2"})
    rows = _rows(RULE, [{"id": "w", "within": "b", "measures": {"opening_net_clear_area": 6}}, _stand_in()], rooms=rooms)
    assert [r["outcome"] for r in rows if r["id"] is None and r["within"]["id"] == "c"] == ["not_applicable"]
    stray = _rows(RULE, [{"id": "w", "within": "typo", "measures": {"opening_net_clear_area": 6}}], rooms=rooms)
    assert [r["outcome"] for r in stray if r["id"] is None] == ["needs_review", "needs_review"]


def test_without_a_room_kind_it_is_checked_as_any_part_in_its_words():
    rows = parts.rows(FLAT, {"emergency_escape_opening": [_stand_in()]}, {"occupancy_group": "R-3"}, ALLOWED)
    assert [(r["outcome"], r["reason"]) for r in rows] == [("needs_review", WORDS)]
    # never a pass or a fail on figures nobody measured (review round 1: a fail proved whatever the figure is, or one
    # given, came through as a fail on the stand-in), and not applicable where the rule isn't the building's
    never = {**FLAT, "check": "opening_net_clear_area >= 5.7 and opening_net_clear_area < 0"}
    for rule, measures in ((never, {}), (FLAT, {"opening_net_clear_area": 1}), (FLAT, {"opening_net_clear_area": 9})):
        rows = parts.rows(rule, {"emergency_escape_opening": [_stand_in(measures=measures)]}, {"occupancy_group": "R-3"},
                          ALLOWED)
        assert [(r["outcome"], r["reason"]) for r in rows] == [("needs_review", WORDS)], (rule["check"], measures)
    rows = parts.rows(FLAT, {"emergency_escape_opening": [_stand_in()]}, {"occupancy_group": "B"}, ALLOWED)
    assert [r["outcome"] for r in rows] == ["not_applicable"]


def test_a_part_said_within_a_room_is_that_rooms_and_never_passes_there():
    """One naming a room sits in its row there, but it stands for parts nobody measured: a review in its words, even
    with figures that would pass (as within none; the house's stand-ins sit in their room), and not applicable where
    the rule isn't the building's."""
    rows = _rows(RULE, [_stand_in(within="b", measures={"opening_net_clear_area": 6})])
    assert [(r["outcome"], r["reason"], r["within"]["id"]) for r in rows] == [("needs_review", WORDS, "b")]
    assert [r["outcome"] for r in _rows(RULE, [_stand_in(within="b")], group="B")] == ["not_applicable"]


def test_its_row_names_no_element():
    """The live eval of GOD-214: "Show in model" on it said its elements aren't in the model. Its review rows say they
    name none (NO_ELEMENT), wherever it sits; a real opening's row never does."""
    good = {"id": "w", "within": "b", "measures": {"opening_net_clear_area": 6}}
    for stand_in in (_stand_in(), _stand_in(within="b")):
        rows = _rows(RULE, [good, stand_in])
        assert [r.get(parts.NO_ELEMENT) for r in rows if r["id"] == "left out"] == [True]
        assert [r.get(parts.NO_ELEMENT) for r in rows if r["id"] == "w"] == [None]
