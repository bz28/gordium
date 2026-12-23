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
    assert own_checkout.other_checkouts(__file__, REPO, pythonpath="") == []
    own_checkout.refuse_other_checkout(__file__, REPO, pythonpath="")


def test_a_tool_in_another_checkout_is_named(tmp_path):
    other = _checkout(tmp_path / "other", worktree=True)
    tool = other / "apps/revit_addin/tools/evals/permit_model_eval.py"
    tool.parent.mkdir(parents=True)
    tool.write_text("", encoding="utf-8")
    got = own_checkout.other_checkouts(tool, REPO, pythonpath="")
    assert len(got) == 1 and "the tool" in got[0] and str(other.resolve()) in got[0]
    with pytest.raises(SystemExit) as stopped:
        own_checkout.refuse_other_checkout(tool, REPO, pythonpath="")
    said = str(stopped.value)
    assert said.startswith("Stopped, nothing written") and str(REPO.resolve()) in said
    assert f"PYTHONPATH set to {other.resolve()}'s packages" in said


def test_a_run_from_inside_another_checkout_is_named(tmp_path):
    other = _checkout(tmp_path / "other")
    (other / "test_data").mkdir()
    got = own_checkout.other_checkouts(None, other / "test_data", pythonpath="")
    assert len(got) == 1 and "it was run from" in got[0] and str(other.resolve()) in got[0]


def test_a_run_from_another_checkout_with_this_checkouts_packages_named_on_pythonpath_goes_on(tmp_path):
    """Review round 1: the installer sets PYTHONPATH to its clone's packages and runs `python -m rule_format publish`
    from whatever folder its shell is in. The code was chosen on purpose, so the folder isn't asked; the tool's own
    file still is."""
    import os
    other = _checkout(tmp_path / "other")
    mine = os.pathsep.join(str(p) for p in sorted((REPO / "packages").iterdir()))
    assert own_checkout.other_checkouts(None, other, pythonpath=mine) == []
    assert own_checkout.other_checkouts(None, other, pythonpath=str(other / "packages/rule_format")) != []
    tool = other / "tool.py"
    tool.write_text("", encoding="utf-8")
    assert own_checkout.other_checkouts(tool, other, pythonpath=mine) != []


def test_a_folder_in_no_checkout_says_nothing(tmp_path):
    assert own_checkout.checkout_of(tmp_path) is None
    assert own_checkout.other_checkouts(None, tmp_path, pythonpath="") == []


def test_a_gordium_package_imported_from_elsewhere_is_named(tmp_path):
    """A mixed path: rule_format from this checkout, design_checker from another."""
    other = _checkout(tmp_path / "other")
    stray = types.ModuleType("design_checker")
    stray.__file__ = str(other / "packages/design_checker/design_checker/__init__.py")
    mine = types.ModuleType("rule_format")
    mine.__file__ = str(REPO / "packages/rule_format/rule_format/__init__.py")
    elsewhere = types.ModuleType("yaml")                  # not Gordium's: never named
    elsewhere.__file__ = str(tmp_path / "site-packages/yaml/__init__.py")
    got = own_checkout.other_checkouts(None, REPO, pythonpath="",
                                       modules={"design_checker": stray, "rule_format": mine, "yaml": elsewhere})
    assert got == [f"its design_checker is imported from {Path(stray.__file__).resolve()}"]


def test_a_namespace_package_from_elsewhere_is_named(tmp_path):
    """Review round 1: model_measurement has no __init__.py (a namespace package, no __file__): its first folder,
    where its parts are found, is asked, and so is each part already imported."""
    other = _checkout(tmp_path / "other")
    folder = other / "packages/model_measurement/model_measurement"
    folder.mkdir(parents=True)
    stray = types.ModuleType("model_measurement")
    stray.__path__ = [str(folder), str(REPO / "packages/model_measurement/model_measurement")]
    got = own_checkout.other_checkouts(None, REPO, pythonpath="", modules={"model_measurement": stray})
    assert got == [f"its model_measurement is imported from {folder.resolve()}"]
    part = types.ModuleType("model_measurement.stops")
    part.__file__ = str(folder / "stops.py")
    mine = types.ModuleType("model_measurement")
    mine.__path__ = [str(REPO / "packages/model_measurement/model_measurement"), str(folder)]
    got = own_checkout.other_checkouts(None, REPO, pythonpath="",
                                       modules={"model_measurement": mine, "model_measurement.stops": part})
    assert got == [f"its model_measurement.stops is imported from {(folder / 'stops.py').resolve()}"]


def test_a_package_not_imported_yet_is_asked_where_it_would_come_from(tmp_path):
    """Review round 1: a script's guard runs before it imports design_checker. In a fresh process with only this
    checkout's rule_format on the path and another checkout's design_checker, the guard names design_checker
    though nothing imported it (make_apartment_answer's own check, as on main before)."""
    import os
    import subprocess
    import sys
    other = _checkout(tmp_path / "other")
    (other / "packages/design_checker/design_checker").mkdir(parents=True)
    (other / "packages/design_checker/design_checker/__init__.py").write_text("", encoding="utf-8")
    env = dict(os.environ, PYTHONPATH=os.pathsep.join([str(REPO / "packages/rule_format"),
                                                      str(other / "packages/design_checker")]))
    code = ("import sys; sys.path.insert(0, sys.argv[1]); import make_apartment_answer as m\n"
            "try:\n    m.own_checkout()\nexcept m.CheckerFailed as e:\n    print('refused:', e)\n"
            "print('design_checker imported:', 'design_checker' in sys.modules)")
    done = subprocess.run([sys.executable, "-c", code, str(REPO / "apps/revit_addin/tools/evals")], cwd=tmp_path,
                          env=env, capture_output=True, text=True, encoding="utf-8", timeout=120)
    assert "refused:" in done.stdout and "its design_checker is imported from" in done.stdout, done.stdout + done.stderr
    assert str(other.resolve()) in done.stdout and "design_checker imported: False" in done.stdout


def test_the_imported_code_s_checkout_is_read_at_each_call(monkeypatch, tmp_path):
    """rule_format.rulebook.REPO read when asked (a test or a tool can't hold an old one)."""
    from rule_format import rulebook
    monkeypatch.setattr(rulebook, "REPO", tmp_path / "elsewhere")
    assert own_checkout.other_checkouts(__file__, tmp_path, pythonpath="") != []


def test_a_package_from_a_worktree_nested_inside_this_checkouts_folder_is_named(tmp_path):
    """Review round 3: a worktree can sit inside the main clone's folder (gordium/gordium_fix632). Its files are under
    the main clone's path but are another checkout's code: named, and its packages on PYTHONPATH aren't taken as
    this checkout's chosen code."""
    main = _checkout(tmp_path / "main")
    wt = _checkout(main / "wt", worktree=True)
    (main / "packages/design_checker/design_checker").mkdir(parents=True)
    ours = types.ModuleType("rule_format")
    ours.__file__ = str(main / "packages/rule_format/rule_format/__init__.py")
    stray = types.ModuleType("design_checker")
    stray.__file__ = str(wt / "packages/design_checker/design_checker/__init__.py")
    part = types.ModuleType("design_checker.egress")
    part.__file__ = str(wt / "packages/design_checker/design_checker/egress.py")
    got = own_checkout.other_checkouts(None, tmp_path, repo=main, pythonpath="",
                                       modules={"rule_format": ours, "design_checker": stray,
                                                "design_checker.egress": part})
    assert got == [f"its design_checker is imported from {Path(stray.__file__).resolve()}",
                   f"its design_checker.egress is imported from {Path(part.__file__).resolve()}"]
    mine = types.ModuleType("design_checker")
    mine.__file__ = str(main / "packages/design_checker/design_checker/__init__.py")
    assert own_checkout.other_checkouts(None, tmp_path, repo=main, pythonpath="",
                                        modules={"rule_format": ours, "design_checker": mine}) == []
    # a run from inside the worktree, its own packages on PYTHONPATH (outside main/packages): the folder is asked
    assert own_checkout.other_checkouts(None, wt, repo=main, pythonpath=str(wt / "packages/rule_format"),
                                        modules={"rule_format": ours, "design_checker": mine}) != []
    # review round 4: a worktree nested inside main/packages itself. Its packages' paths start with main/packages,
    # but they are another checkout's, so they don't make the run this checkout's choice: the folder is still asked
    wt2 = _checkout(main / "packages" / "wt2", worktree=True)
    got = own_checkout.other_checkouts(None, wt2, repo=main, pythonpath=str(wt2 / "packages/rule_format"),
                                       modules={"rule_format": ours})
    assert got and any("it was run from" in w for w in got), got
