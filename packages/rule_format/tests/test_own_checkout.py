"""GOD-185: a tool runs on its own checkout's code or not at all (rule_format/own_checkout.py). Each way another
checkout's code gets in is named: the tool's own file in another checkout, the folder it was run from inside another,
or one of Gordium's packages imported from elsewhere; a folder in no checkout says nothing."""

import types
from pathlib import Path

import pytest

from rule_format import own_checkout
from rule_format.rulebook import REPO


def _checkout(where: Path, worktree: bool = False) -> Path:
    """A folder that looks like a Gordium checkout: a .git (a file in a worktree) and packages/rule_format/."""
    (where / "packages/rule_format/rule_format").mkdir(parents=True)
    if worktree:
        (where / ".git").write_text("gitdir: elsewhere\n", encoding="utf-8")
    else:
        (where / ".git").mkdir()
    return where


def test_this_checkout_run_from_itself_is_its_own():
    assert own_checkout.checkout_of(REPO / "packages/rule_format/rule_format/rulebook.py") == REPO.resolve()
    assert own_checkout.other_checkouts(__file__, REPO) == []
    own_checkout.refuse_other_checkout(__file__, REPO)


def test_a_tool_in_another_checkout_is_named(tmp_path):
    other = _checkout(tmp_path / "other", worktree=True)
    tool = other / "apps/revit_addin/tools/evals/permit_model_eval.py"
    tool.parent.mkdir(parents=True)
    tool.write_text("", encoding="utf-8")
    got = own_checkout.other_checkouts(tool, REPO)
    assert len(got) == 1 and "the tool" in got[0] and str(other.resolve()) in got[0]
    with pytest.raises(SystemExit) as stopped:
        own_checkout.refuse_other_checkout(tool, REPO)
    said = str(stopped.value)
    assert said.startswith("Stopped, nothing written") and str(REPO.resolve()) in said
    assert f"PYTHONPATH set to {other.resolve()}'s packages" in said


def test_a_run_from_inside_another_checkout_is_named(tmp_path):
    other = _checkout(tmp_path / "other")
    (other / "test_data").mkdir()
    got = own_checkout.other_checkouts(None, other / "test_data")
    assert len(got) == 1 and "it was run from" in got[0] and str(other.resolve()) in got[0]


def test_a_folder_in_no_checkout_says_nothing(tmp_path):
    assert own_checkout.checkout_of(tmp_path) is None
    assert own_checkout.other_checkouts(None, tmp_path) == []


def test_a_gordium_package_imported_from_elsewhere_is_named(tmp_path):
    """A mixed path: rule_format from this checkout, design_checker from another."""
    other = _checkout(tmp_path / "other")
    stray = types.ModuleType("design_checker")
    stray.__file__ = str(other / "packages/design_checker/design_checker/__init__.py")
    mine = types.ModuleType("rule_format")
    mine.__file__ = str(REPO / "packages/rule_format/rule_format/__init__.py")
    elsewhere = types.ModuleType("yaml")                  # not Gordium's: never named
    elsewhere.__file__ = str(tmp_path / "site-packages/yaml/__init__.py")
    got = own_checkout.other_checkouts(None, REPO, modules={"design_checker": stray, "rule_format": mine,
                                                              "yaml": elsewhere})
    assert got == [f"its design_checker is imported from {Path(stray.__file__).resolve().parent}"]


def test_the_imported_code_s_checkout_is_read_at_each_call(monkeypatch, tmp_path):
    """rule_format.rulebook.REPO read when asked (a test or a tool can't hold an old one)."""
    from rule_format import rulebook
    monkeypatch.setattr(rulebook, "REPO", tmp_path / "elsewhere")
    assert own_checkout.other_checkouts(__file__, tmp_path) != []
