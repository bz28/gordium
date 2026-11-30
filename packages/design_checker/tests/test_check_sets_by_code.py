"""A rule's check set is placed by the same piece of its book the "By code" view files its row under
(rule_format/check_sets.py `where` and design_checker/contents.py `in_code` read a rule's first quote the same way), so
the set a row is in and the chapter the pane shows it in never disagree. Every rule of every state law folder with a
contents list (Maine's books have none, so no "By code" view to agree with)."""

import pytest

from rule_format import check_sets
from rule_format.rulebook import REPO, load, rulebook_paths, rules_folder, state_folders

from design_checker import contents


@pytest.mark.parametrize("folder", [f for f in state_folders(REPO) if rulebook_paths(rules_folder(f))],
                         ids=lambda f: f.name)
def test_a_rules_section_is_the_one_by_code_shows(folder):
    books = contents.books([{"key": "law", "folder": folder, "documents": {}}], None, None)
    if not books["law"]:
        pytest.skip(f"{folder.name} has no contents list: no By code view")
    locator = check_sets.Locator.for_folder(folder)
    compared = 0
    for path in rulebook_paths(rules_folder(folder)):
        for rule in load(path).get("rules") or []:
            shown = contents.in_code({"rule": rule["id"], "group": "law", "law_key": "law"}, rule, books)
            file, section, _chapter = check_sets.where(rule, locator)
            assert shown is not None, rule["id"]
            assert (file, section) == (shown["file"], check_sets.section_of(shown["piece"])), rule["id"]
            compared += 1
    assert compared > 0
