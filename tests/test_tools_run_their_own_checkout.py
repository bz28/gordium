"""GOD-185: every recorder and generator stops, with a plain message, when the Gordium code it imported isn't its own
checkout's (rule_format/own_checkout.py, one helper for every tool). A worktree's tool run with the main clone's
venv and no PYTHONPATH imports the main clone's code, reads its rules and certificates, and would record what they
give as the worktree's answers."""

import os
import shutil
import subprocess
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
GUARD = "refuse_other_checkout(__file__)"
# the command lines that don't make the guard: each never records or generates anything from Gordium's code
EXEMPT = {
    "packages/design_checker/design_checker/__main__.py": "the worker the hosts start; it answers, never records",
    "packages/design_checker/design_checker/context_box.py": "a host's context-map lookup: prints, records nothing",
    "packages/design_checker/design_checker/lookup_box.py": "a host's address lookup: prints, records nothing",
    "packages/site_lookup/site_lookup/__main__.py": "prints a lookup of the live services",
    "packages/model_measurement/model_measurement/interior/__main__.py": "prints a description's measures",
    "apps/revit_addin/tools/evals/goldens_same_but.py": "imports none of Gordium's code (compares files)",
    "apps/revit_addin/tools/evals/make_stair_building.py": "imports none of Gordium's code (data by hand)",
    "apps/revit_addin/tools/evals/make_swing_build_data.py": "imports none of Gordium's code (data by hand)",
    "apps/revit_addin/tools/evals/make_twelve_unit_building.py": "imports none of Gordium's code (data by hand)",
    "apps/revit_addin/tools/eval_marks_request.py": "imports none of Gordium's code (turns marks into a request)",
    "apps/revit_addin/tools/extract_build_data.py": "imports none of Gordium's code (copies a script's data out)",
}
GORDIUM = ("design_checker", "rule_format", "model_measurement", "permit_sheets", "section_labeling", "site_lookup",
           "envelope_builder", "project_report", "excel_export", "rule_export", "rule_drafting", "document_extraction",
           "make_apartment_answer")


def _command_lines() -> list[Path]:
    out = []
    for where in ("packages", "apps/revit_addin/tools"):
        for p in sorted((REPO / where).rglob("*.py")):
            if "tests" in p.relative_to(REPO).parts:
                continue
            if 'if __name__ == "__main__":' in p.read_text(encoding="utf-8"):
                out.append(p)
    return out


def test_every_command_line_tool_refuses_another_checkouts_code():
    tools = _command_lines()
    assert len(tools) >= 40
    missing = [p.relative_to(REPO).as_posix() for p in tools
               if GUARD not in p.read_text(encoding="utf-8") and p.relative_to(REPO).as_posix() not in EXEMPT]
    assert not missing, f"call rule_format.own_checkout.refuse_other_checkout(__file__) first in: {missing}"
    assert set(EXEMPT) <= {p.relative_to(REPO).as_posix() for p in tools}, "an exemption names no tool"


def test_an_exempt_data_script_really_imports_none_of_gordiums_code():
    for name, why in EXEMPT.items():
        if "imports none" not in why:
            continue
        text = (REPO / name).read_text(encoding="utf-8")
        imported = [g for g in GORDIUM if f"import {g}" in text or f"from {g}" in text]
        assert not imported, (name, imported)


def _other_checkout(tmp_path: Path) -> Path:
    other = tmp_path / "other_checkout"
    (other / "packages/rule_format/rule_format").mkdir(parents=True)
    (other / ".git").write_text("gitdir: elsewhere\n", encoding="utf-8")          # as a worktree's
    return other


def _env() -> dict:
    """This checkout's packages first on the path, as an editable install of it would give."""
    paths = [str(p) for p in sorted((REPO / "packages").iterdir()) if (p / p.name).is_dir()]
    return dict(os.environ, PYTHONPATH=os.pathsep.join(paths), PYTHONUTF8="1")


def test_a_module_run_from_inside_another_checkout_stops(tmp_path):
    """`python -m design_checker.goldens --check` run from another checkout's folder, its code found as an editable
    install finds it (on the path, no PYTHONPATH naming it): it stops before anything is run, saying which checkout
    is which."""
    other = _other_checkout(tmp_path)
    env = {k: v for k, v in _env().items() if k != "PYTHONPATH"}
    code = ("import runpy, sys; sys.path[:0] = sys.argv[1].split(';'); sys.argv = ['goldens', '--check']; "
            "runpy.run_module('design_checker.goldens', run_name='__main__')")
    paths = ";".join(str(p) for p in sorted((REPO / "packages").iterdir()) if (p / p.name).is_dir())
    done = subprocess.run([sys.executable, "-c", code, paths], cwd=other, env=env, capture_output=True, text=True,
                          encoding="utf-8", timeout=300)
    assert done.returncode == 1, done.stdout + done.stderr
    assert "Stopped, nothing written" in done.stderr and str(other.resolve()) in done.stderr
    assert "cases" not in done.stdout                    # nothing was run


def test_a_script_of_another_checkout_with_this_checkouts_packages_on_its_path_stops(tmp_path):
    """A worktree's script imports the main clone's code: here another checkout's copy of the permit model eval run
    with this checkout's packages on its path. It stops before reading or writing anything."""
    other = _other_checkout(tmp_path)
    script = other / "apps/revit_addin/tools/evals/permit_model_eval.py"
    script.parent.mkdir(parents=True)
    shutil.copyfile(REPO / "apps/revit_addin/tools/evals/permit_model_eval.py", script)
    (other / "test_data/permit_models").mkdir(parents=True)
    (other / "test_data/permit_models/EVAL.md").write_text("before\n", encoding="utf-8")
    done = subprocess.run([sys.executable, str(script), "render"], cwd=tmp_path, env=_env(), capture_output=True,
                          text=True, encoding="utf-8", timeout=300)
    assert done.returncode == 1, done.stdout + done.stderr
    assert "Stopped, nothing written: the tool" in done.stderr and str(other.resolve()) in done.stderr
    assert (other / "test_data/permit_models/EVAL.md").read_text(encoding="utf-8") == "before\n"
