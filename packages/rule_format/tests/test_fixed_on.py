"""A per-part rule's fixed_on (GOD-17): how a result is fixed in the model, its type or its placement. The tag is rule
data, held here to the reviewed table's reading (rule_format/fixed_on.yaml), and display only."""

import pytest

from rule_format import fixed_on, parts
from rule_format.rulebook import (APPROVED_FIELDS, building_code_rulebook, law_folders, load)


def _rules():
    for folder in law_folders():
        book = building_code_rulebook(folder)
        if book is None:
            continue
        for r in load(book).get("rules") or []:
            if isinstance(r, dict) and r.get("for_each"):
                yield folder.name, r


RULES = list(_rules())
BY_ID = {r["id"]: r for _, r in RULES}


def test_the_table_names_only_real_part_kinds_and_measures():
    t = fixed_on.table()
    kinds = parts.registry()
    assert t["kinds"] and t["kinds"] <= set(kinds)
    every = parts.all_measures()
    assert t["type"] and t["type"] <= every, sorted(t["type"] - every)
    assert t["qualifiers"] <= every, sorted(t["qualifiers"] - every)
    assert t["neither"] <= every, sorted(t["neither"] - every)
    assert not t["type"] & t["qualifiers"] and not t["type"] & t["neither"] and not t["qualifiers"] & t["neither"]


def test_every_rule_carries_the_tables_tag():
    assert len(RULES) > 300                                 # the state laws' per-part rules, read
    wrong = [(law, r["id"], r.get("fixed_on"), fixed_on.derive(r)) for law, r in RULES
             if r.get("fixed_on") != fixed_on.derive(r)]
    assert not wrong, wrong[:10]
    tagged = [r for _, r in RULES if r.get("fixed_on")]
    assert {r["fixed_on"] for r in tagged} == {"type", "placement"}
    assert len(tagged) > 100


@pytest.mark.parametrize("rule, tag", [
    # the brief's examples (GOD-17): a door's width, its fire rating and a stair's risers are its type's
    ("general.bc_1010_1_1_door_width", "type"),
    ("general.bc_table_716_1_2__corridor_doors_rating", "type"),
    ("general.bc_1011_5_2_riser_height", "type"),
    ("general.bc_1031_3_1_escape_opening_min_area", "type"),
    # its swing, how far a space's exits are apart and the rooms its egress passes through are where it is
    ("general.bc_1010_1_2_1_direction_of_swing", "placement"),
    ("general.bc_1007_1_1_space_remoteness", "placement"),
    ("general.bc_1016_2_intervening_spaces_other_groups", "placement"),
    # a window kept from falls by a device on its type or by a sill moved up: either fix, so no split
    ("general.bc_1015_8_window_openings", None),
    # how a door or window operates is its family's and type's (review round 1: these limited only "qualifiers")
    ("general.r318_2_egress_door_side_hinged", "type"),
    ("general.r319_1_sleeping_room_escape_opening_operable", "type"),
    ("general.r319_3_escape_door_side_hinged_or_sliding", "type"),
    # a corridor's rating is its walls' types': nothing to move, no type of its own to split by (review round 1)
    ("general.bc_table_1020_2_r", None),
    # a qualifier that is the requirement itself in one rule: overridden by hand (review round 2)
    ("general.ibc_1008_1_2_door_swing", None),
])
def test_how_each_kind_of_result_is_fixed(rule, tag):
    assert BY_ID[rule].get("fixed_on") == tag


def test_every_override_names_a_real_rule_and_a_tag():
    t = fixed_on.table()
    assert set(t["overrides"]) <= set(BY_ID), sorted(set(t["overrides"]) - set(BY_ID))
    assert set(t["overrides"].values()) <= {*fixed_on.VALUES, "none"}


def test_a_story_rule_is_never_split():
    # each story is its own level, one result each: nothing to split
    assert all("fixed_on" not in r for _, r in RULES if r["for_each"] == "story")


@pytest.mark.parametrize("rule, problem", [
    ({"for_each": "stair", "fixed_on": "type"}, None),
    ({"for_each": "stair", "fixed_on": "placement"}, None),
    ({"for_each": "stair", "fixed_on": "instance"}, "one of"),
    ({"fixed_on": "type"}, "only goes with 'for_each'"),
])
def test_a_tag_is_type_or_placement_on_a_rule_for_each_part(rule, problem):
    got = fixed_on.problems(rule)
    assert (not got) if problem is None else (len(got) == 1 and problem in got[0])


def test_the_tag_is_display_only_never_in_the_approval_fingerprint():
    assert "fixed_on" not in APPROVED_FIELDS
    assert "fixed_on" not in parts.PART_FIELDS
