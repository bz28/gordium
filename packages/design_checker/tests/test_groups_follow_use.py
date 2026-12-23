"""GOD-64: a use people sleep in, stated beside occupancy groups holding no Group R, needs review (the use or the groups
is stale), never a check run as the groups alone (a bed and breakfast with the A-1 set for a use before ran as Group
A-1, so its sleeping-room rules never ran)."""

import pytest

from design_checker import code_scope


@pytest.mark.parametrize("use", ["one_family_detached", "one_family_detached_zero_lot_line", "one_family_semi_detached",
                                 "two_family", "one_family_attached", "multiple_family", "fraternity_sorority_group_house",
                                 "dormitory", "bed_and_breakfast_inn", "hotel_motel"])
@pytest.mark.parametrize("groups", [["A-1"], ["B"], ["A-2", "S-2"]])
def test_a_use_people_sleep_in_with_no_group_r_stated_needs_review(use, groups):
    got = code_scope.decide({"use": use}, {"occupancy_groups": groups})
    assert got["code"] is None, got["why"]
    assert got["ask_headline"] == code_scope.USE_GROUP_CONFLICT
    assert set(got["ask_facts"]) >= {"use", "occupancy_groups"}, got["ask_facts"]
    # the houses R101.2 lists already said so (the Residential Code's own guard); the rest say it now
    if use not in code_scope.HOUSES and use != code_scope.ATTACHED:
        assert "hold no Group R" in got["why"], got["why"]


def test_the_bed_and_breakfast_of_the_issue_is_never_checked_as_group_a1():
    got = code_scope.decide({"use": "bed_and_breakfast_inn", "rooms_let_for_profit": 4}, {"occupancy_groups": ["A-1"]})
    assert got["code"] is None
    assert "Bed-and-breakfast inn" in got["why"] or "bed" in got["why"].lower()


@pytest.mark.parametrize("use,groups", [("multiple_family", ["R-2"]), ("multiple_family", ["R-2", "A-2"]),
                                        ("hotel_motel", ["R-1", "A-2"]), ("dormitory", ["R-2"]),
                                        ("bed_and_breakfast_inn", ["R-1"])])
def test_a_group_r_among_the_groups_still_decides_the_building_code(use, groups):
    assert code_scope.decide({"use": use}, {"occupancy_groups": groups})["code"] == code_scope.BUILDING


@pytest.mark.parametrize("use,groups", [("nursing_home", ["I-2"]), ("restaurant_or_tavern", ["A-2"]),
                                        ("business_or_professional_office", ["B"])])
def test_a_use_no_one_sleeps_in_is_decided_by_its_groups_as_before(use, groups):
    assert code_scope.decide({"use": use}, {"occupancy_groups": groups})["code"] == code_scope.BUILDING


def test_the_list_tested_is_every_use_people_sleep_in():
    assert code_scope.SLEEPING_USES == {"one_family_detached", "one_family_detached_zero_lot_line",
                                        "one_family_semi_detached", "two_family", "one_family_attached",
                                        "multiple_family", "fraternity_sorority_group_house", "dormitory",
                                        "bed_and_breakfast_inn", "hotel_motel"}
