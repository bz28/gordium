"""Check sets (rule_format/check_sets.py): every rule of every law folder is in exactly one set, worked out from where
its first quote is in its book by the small mapping in check_sets.yaml, and the mapping itself is refused when it
names an unknown set, leaves a set out of the presets, names a book no sources.yaml lists, or keeps an exception that
names no rule or changes nothing. A set never decides a result: it is data for the pane (docs/decisions/
2026-11-29_check_sets.md)."""

import copy

import pytest

from rule_format import check_sets
from rule_format.rulebook import REPO

BCNYS = "gov.ny.building.2025.pdf"
RCNYS = "gov.ny.residential.2025.pdf"


@pytest.fixture(scope="module")
def placed():
    found, rows = check_sets.problems()
    return found, {(r["folder"], r["id"]): r for r in rows}


def test_every_rule_is_in_a_set(placed):
    found, rows = placed
    assert found == []
    assert rows and all(r["set"] in check_sets.set_names() for r in rows.values())


def test_every_law_folders_rules_are_placed(placed):
    """Each law folder with rules has them all placed: the Building Code's 884, the Residential Code's, Maine's and
    every Ithaca district's (at least: rules are added, never fewer than today)."""
    _, rows = placed
    folders = {}
    for folder, _id in rows:
        folders[folder] = folders.get(folder, 0) + 1
    assert folders["new_york/new_york_state_building"] >= 884
    assert folders["new_york/new_york_state"] >= 115
    assert folders["maine/maine_state"] >= 67
    assert folders["new_york/ithaca_city"] >= 600


@pytest.mark.parametrize("folder, rule, expected, how", [
    # zoning: every rule of a place
    ("new_york/ithaca_city", "R-1b.rear_yard", "zoning", "place"),
    # the Building Code: chapter defaults
    ("new_york/new_york_state_building", "general.bc_1004_7_outdoor_areas", "occupant_load_and_exits", "section 1004"),
    ("new_york/new_york_state_building", "general.bc_1003_2_ceiling_height", "exit_separation_and_corridors",
     "chapter 10"),
    ("new_york/new_york_state_building", "general.bc_1009_6_3_area_of_refuge_size", "accessible_exits", "section 1009"),
    ("new_york/new_york_state_building", "general.bc_1010_1_1_door_width", "stairs_ramps_and_doors", "section 1010"),
    # the longest section wins: 1010.2 (door operations) inside 1010 (doors)
    ("new_york/new_york_state_building", "general.bc_1010_2_8_panic_hardware", "door_hardware_and_labels",
     "section 1010.2"),
    ("new_york/new_york_state_building", "general.bc_1023_9_stairway_identification_signs", "signs_and_lighting",
     "section 1023.9"),
    ("new_york/new_york_state_building", "general.bc_1023_13_standpipes", "alarms_and_standpipes", "section 1023.13"),
    # the same standpipe requirement in exit passageways and at horizontal exits: with the stairways' (review round 1)
    ("new_york/new_york_state_building", "general.bc_1024_9_exit_passageway_standpipes", "alarms_and_standpipes",
     "section 1024.9"),
    ("new_york/new_york_state_building", "general.bc_1026_5_horizontal_exit_standpipes", "alarms_and_standpipes",
     "section 1026.5"),
    ("new_york/new_york_state_building", "general.bc_1023_2_enclosure_construction", "stairs_ramps_and_doors",
     "section 1023"),
    ("new_york/new_york_state_building", "general.bc_1004_9_posting", "signs_and_lighting", "section 1004.9"),
    # 1006.2.2.6 limits only travel distance (R-3 and R-4 with NFPA 13D), as 1017.2 does (review round 2)
    ("new_york/new_york_state_building", "general.bc_1006_2_2_6_r3_r4_nfpa_13d", "travel_distance", "section 1006.2.2.6"),
    # a table is in the section it is numbered by: Table 716.1(2) is 716.1's, Chapter 7's
    ("new_york/new_york_state_building", "general.bc_table_716_1_2__corridors", "rated_walls_and_shafts", "chapter 7"),
    ("new_york/new_york_state_building", "general.bc_716_2_9_1_fire_door_labels", "door_hardware_and_labels",
     "section 716.2.9"),
    ("new_york/new_york_state_building", "general.bc_716_1_2_2_1_glazing_identification", "door_hardware_and_labels",
     "section 716.1.2.2"),
    ("new_york/new_york_state_building", "general.bc_903_3_1_2_nfpa_13r_limits", "sprinklers", "section 903"),
    ("new_york/new_york_state_building", "general.bc_1031_2_escape_opening_where_required", "escape_windows",
     "section 1031"),
    # a rule kept in Chapter 10's file is placed by where its quote is: 407.4.2, Chapter 4
    ("new_york/new_york_state_building", "general.bc_407_4_2_sleeping_room_travel", "occupancy_and_special_uses",
     "chapter 4"),
    # the Residential Code: by section, and its two exceptions
    ("new_york/new_york_state", "general.r319_2_1_escape_opening_min_net_clear_area", "escape_windows",
     "section R319"),
    ("new_york/new_york_state", "general.r315_5_2_2_sleeping_loft_stair_riser_height", "stairs_ramps_and_doors",
     "section R315.5"),
    ("new_york/new_york_state", "general.r315_2_sleeping_loft_floor_area_limit", "occupancy_and_special_uses",
     "section R315"),
    ("new_york/new_york_state", "general.r318_2_egress_door_readily_openable", "door_hardware_and_labels", "rule"),
    ("new_york/new_york_state", "general.bf103_2_escape_opening_into_patio_cover_unenclosed", "escape_windows",
     "rule"),
    ("new_york/new_york_state", "general.bf103_2_exit_into_patio_cover_r318_exits", "stairs_ramps_and_doors",
     "chapter BF"),
    # Maine: the 2009 IBC and NFPA 101, by section
    ("maine/maine_state", "general.ibc_1016_1_travel_distance", "travel_distance", "section 1016"),
    ("maine/maine_state", "general.ibc_1015_2_1_remoteness", "exit_separation_and_corridors", "section 1015.2"),
    ("maine/maine_state", "general.nfpa_16_2_2_2_2_panic_hardware", "door_hardware_and_labels", "section 16.2.2.2"),
    # "Doors complying with 7.2.1" is the whole door (width, swing, force), as the Building Code's 1010 (round 1)
    ("maine/maine_state", "general.nfpa_16_2_2_2_1_doors_complying_with", "stairs_ramps_and_doors", "section 16.2.2.2.1"),
    ("maine/maine_state", "general.nfpa_17_2_2_2_1_doors_complying_with", "stairs_ramps_and_doors", "section 17.2.2.2.1"),
    ("maine/maine_state", "general.nfpa_table_7_3_1_2_other_uses", "occupant_load_and_exits", "section 7.3"),
    ("maine/maine_state", "general.ibc_508_2_4_separation", "occupancy_and_special_uses", "chapter 5"),
])
def test_rules_land_where_an_architect_looks(placed, folder, rule, expected, how):
    _, rows = placed
    row = rows[(folder, rule)]
    assert (row["set"], row["how"]) == (expected, how)


@pytest.mark.parametrize("piece, section, chapter", [
    ("1006.2.1", "1006.2.1", "10"), ("Table 716.1(2)", "716.1", "7"), ("Table 1006.3.4(2)", "1006.3.4", "10"),
    ("202:floor_area_gross", "202", "2"), ("407.4.2", "407.4.2", "4"), ("R318.7.5", "R318.7.5", "R3"),
    ("BF103.2", "BF103.2", "BF"), ("16.2.5.3.1", "16.2.5.3.1", "16"), ("Table 7.3.1.2", "7.3.1.2", "7"),
    ("Table 6.1.14.4.1(b)", "6.1.14.4.1", "6"), (None, None, None), ("", None, None),
])
def test_section_and_chapter_of_a_piece(piece, section, chapter):
    assert check_sets.section_of(piece) == section
    assert check_sets.chapter_of(section) == chapter


def test_a_section_entry_holds_only_its_own_subsections():
    """"1010.2" holds 1010.2.8 but never 1010.20 or 1010.21: sections are matched on whole numbers between dots."""
    data = {"books": {BCNYS: {"sections": {"1010.2": "door_hardware_and_labels"}}}}
    assert check_sets._placed("x", BCNYS, "1010.2.8", "10", data)[0] == "door_hardware_and_labels"
    assert check_sets._placed("x", BCNYS, "1010.21", "10", data)[0] is None
    assert check_sets._placed("x", BCNYS, "1010", "10", data)[0] is None


def test_a_book_placed_whole():
    data = check_sets.mapping()
    assert check_sets._placed("x", "gov.ny.existing.2025.pdf", "806.2", "8", data) == ("existing_building", "whole")


def test_every_set_is_in_exactly_one_preset():
    data = check_sets.mapping()
    in_presets = [k for p in check_sets.presets(data) for k in p["sets"]]
    assert sorted(in_presets) == sorted(check_sets.set_names(data))
    assert [p["key"] for p in check_sets.presets(data)] == ["schematic_design", "design_development",
                                                             "construction_documents"]
    assert len(check_sets.set_names(data)) <= check_sets.MAX_SETS


# ---- what validation refuses ------------------------------------------------------------------------------------

def _documents():
    return check_sets._documents(REPO)


def test_the_mapping_as_committed_has_no_problems():
    assert check_sets.mapping_problems(check_sets.mapping(), _documents()) == []


@pytest.mark.parametrize("change, expected", [
    (lambda d: d["books"][BCNYS]["chapters"].__setitem__("8", "finishes"),
     f"books.{BCNYS}.chapters.8: 'finishes' is not a set"),
    (lambda d: d["presets"][0]["sets"].append("stairs_ramps_and_doors"),
     "set 'stairs_ramps_and_doors' is in 2 presets: each set is in exactly one"),
    (lambda d: d["presets"][2]["sets"].remove("signs_and_lighting"),
     "set 'signs_and_lighting' is in 0 presets: each set is in exactly one"),
    (lambda d: d["presets"][0]["sets"].append("no_such_set"), "presets[0]: unknown set 'no_such_set'"),
    (lambda d: d["books"].__setitem__("no_such_book.pdf", {"whole": "zoning"}),
     "books: 'no_such_book.pdf' is not a document any sources.yaml lists"),
    (lambda d: d.__setitem__("places", "zonin"), "places: 'zonin' is not a set"),
    (lambda d: d["sets"].append(dict(d["sets"][0])), "sets: 'zoning' is listed more than once"),
    (lambda d: d["sets"][0].__setitem__("name", " "), "sets[0]: name must be words"),
    (lambda d: d["sets"][0].pop("covers"), "sets[0]: must have exactly key, name and covers"),
    (lambda d: d["books"][BCNYS].__setitem__("chapter", {}), f"books.{BCNYS}: must have only chapters, sections, "
                                                             "rules and whole"),
    (lambda d: d["books"][BCNYS]["sections"].__setitem__(1010, "stairs_ramps_and_doors"),
     f"books.{BCNYS}.sections: 1010 must be quoted text"),
    (lambda d: d.__setitem__("extra", 1), "unknown key 'extra'"),
])
def test_a_broken_mapping_is_refused(change, expected):
    data = copy.deepcopy(check_sets.mapping())
    change(data)
    assert expected in check_sets.mapping_problems(data, _documents())


@pytest.mark.parametrize("change, expected", [
    (lambda d: d.__setitem__("places", ["zoning"]), "places: ['zoning'] is not a set"),
    (lambda d: d["books"][BCNYS]["sections"].__setitem__("903", ["sprinklers"]),
     f"books.{BCNYS}.sections.903: ['sprinklers'] is not a set"),
    (lambda d: d["sets"][0].__setitem__("key", ["zoning"]), "sets[0]: key ['zoning'] must be lowercase with underscores"),
    (lambda d: d["presets"][0]["sets"].append({"a": 1}), "presets[0]: unknown set {'a': 1}"),
    (lambda d: d["books"]["gov.ny.existing.2025.pdf"].__setitem__("whole", ["x"]),
     "books.gov.ny.existing.2025.pdf.whole: ['x'] is not a set"),
    (lambda d: d["presets"][0].__setitem__("key", ["x"]), "presets[0]: key ['x'] must be lowercase with underscores"),
])
def test_a_value_of_the_wrong_kind_is_reported_never_raised(change, expected, tmp_path):
    """A list or a mapping where a set's key belongs is a problem the validator reports, never an error that stops it
    (review round 1: it raised TypeError, unhashable type)."""
    data = copy.deepcopy(check_sets.mapping())
    change(data)
    assert expected in check_sets.mapping_problems(data, _documents())
    assert expected in _problems_with(tmp_path, data)


def test_the_sets_table_says_a_broken_mappings_problems(tmp_path, monkeypatch, capsys):
    """`python -m rule_format sets` on a mapping with problems prints them, never a traceback (round 1: KeyError)."""
    data = copy.deepcopy(check_sets.mapping())
    del data["presets"][0]["sets"]
    _problems_with(tmp_path, data)                       # writes it
    monkeypatch.setattr(check_sets, "SETS_FILE", tmp_path / "check_sets.yaml")
    assert check_sets.main([]) == 1
    assert "✗ presets[0]: must have exactly key, name and sets" in capsys.readouterr().out


def test_more_than_fifteen_sets_is_refused():
    data = copy.deepcopy(check_sets.mapping())
    for i in range(check_sets.MAX_SETS + 1 - len(data["sets"])):
        data["sets"].append({"key": f"extra_{i}", "name": "Extra", "covers": "Extra."})
        data["presets"][0]["sets"].append(f"extra_{i}")
    assert any("more than 15" in p for p in check_sets.mapping_problems(data, _documents()))


def _problems_with(tmp_path, data):
    import yaml
    path = tmp_path / "check_sets.yaml"
    path.write_text(yaml.safe_dump(data, sort_keys=False), encoding="utf-8")
    return check_sets.problems(REPO, path)[0]


def test_a_chapter_nobody_placed_is_refused_naming_where_it_is(tmp_path):
    """A new chapter's rules are never placed by guess: take Chapter 8 out and each of its rules is refused, naming
    its book, section and chapter and where to place it."""
    data = copy.deepcopy(check_sets.mapping())
    del data["books"][BCNYS]["chapters"]["8"]
    found = _problems_with(tmp_path, data)
    assert len(found) >= 67
    assert all(p.startswith("new_york/new_york_state_building: general.bc_") and ", chapter 8)" in p for p in found)
    assert ("new_york/new_york_state_building: general.bc_803_1_finish_classification: no check set (its first quote is in "
            f"{BCNYS}, section 803.1, chapter 8): place its chapter or section in rule_format/check_sets.yaml"
            in found)


def test_an_exception_naming_no_rule_is_refused(tmp_path):
    data = copy.deepcopy(check_sets.mapping())
    data["books"][RCNYS]["rules"]["general.r999_gone"] = "escape_windows"
    assert (f"books.{RCNYS}.rules: 'general.r999_gone' is not a rule whose first quote is in {RCNYS}"
            in _problems_with(tmp_path, data))


def test_an_exception_that_changes_nothing_is_refused(tmp_path):
    data = copy.deepcopy(check_sets.mapping())
    data["books"][RCNYS]["rules"]["general.r319_3_escape_door_side_hinged_or_sliding"] = "escape_windows"
    assert (f"books.{RCNYS}.rules: 'general.r319_3_escape_door_side_hinged_or_sliding' would be in 'escape_windows' "
            "anyway: take the exception out" in _problems_with(tmp_path, data))


def test_an_exception_of_another_book_is_not_found(tmp_path):
    """Exceptions are kept per book: a Residential Code rule's id under the Building Code names no rule there."""
    data = copy.deepcopy(check_sets.mapping())
    data["books"][BCNYS]["rules"] = {"general.r318_2_egress_door_readily_openable": "door_hardware_and_labels"}
    assert any(p.startswith(f"books.{BCNYS}.rules: 'general.r318_2_egress_door_readily_openable' is not a rule")
               for p in _problems_with(tmp_path, data))


def test_the_validator_refuses_an_unplaced_rule(monkeypatch, capsys):
    """`python -m rule_format` fails when check sets have a problem, and says it."""
    from rule_format import __main__ as cli
    monkeypatch.setattr(check_sets, "problems", lambda repo: (["new_york/x: general.y: no check set"], []))
    assert cli.main() == 1
    out = capsys.readouterr().out.replace("\\", "/")
    assert "✗ packages/rule_format/rule_format/check_sets.yaml: 0 rules placed\n    new_york/x: general.y: no check set\n" in out


def test_a_rule_with_no_source_is_not_placed():
    locator = check_sets.Locator({})
    assert check_sets.where({"id": "x"}, locator) == (None, None, None)
    assert check_sets.set_of({"id": "x", "sources": [{"file": BCNYS, "page": 1, "lines": [1, 2]}]}, False,
                             locator) is None
    assert check_sets.set_of({"id": "R-1b.x"}, True) == "zoning"
