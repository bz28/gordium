"""GOD-185, review round 1: each eval tool that saves the checker's answer refuses one that lists a law dropped
(design_checker/recorders.py), and writes nothing. One test per tool, so a refusal taken out fails here."""

from __future__ import annotations

import importlib.util
import json
import sys
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[4]
EVALS = REPO / "apps/revit_addin/tools/evals"
sys.path.insert(0, str(EVALS))

LAW = "new_york/new_york_state_building"
SHORT = {"dropped_laws": [{"law": LAW, "title": "Egress (NY State Building Code 2025)",
                           "why": ["no certificate at x: run python -m rule_format publish"], "certificate": True}]}
SAID = f"short of a whole law.*{LAW}.*no certificate at x"


def _tool(name: str):
    spec = importlib.util.spec_from_file_location(name, EVALS / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def test_the_apartment_answers_refuse_a_short_answer_and_keep_the_earlier_file(tmp_path):
    """The four-unit and twelve-unit answer files (and the five-facts and checklist answers, made through text())."""
    tool = _tool("make_apartment_answer")
    out = tmp_path / "a.json"
    out.write_text("earlier", encoding="utf-8")
    with pytest.raises(tool.CheckerFailed, match=SAID):
        tool.write(out, answer=lambda request: {"ok": True, "result": {"rows": [], **SHORT}}, publish=lambda: [])
    assert out.read_text(encoding="utf-8") == "earlier" and [p.name for p in tmp_path.iterdir()] == ["a.json"]


def test_the_odyssey_answer_carries_the_list_and_is_not_written_short(monkeypatch, tmp_path):
    from rule_format import published
    maker = _tool("make_odyssey_answer")
    monkeypatch.setattr(maker.egress, "laws", lambda j: {"place": "Portland, ME", "laws": []})
    monkeypatch.setattr(maker.egress, "check", lambda *a, **k: {"sections": [], "items": [], **SHORT})
    monkeypatch.setattr(maker.egress, "add_to_view", lambda view, got, place: view.update(sections=[]))
    got = maker.answer({})
    assert got["result"]["dropped_laws"] == SHORT["dropped_laws"]          # copied into the answer it writes
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: [])
    src = tmp_path / "interior.json"
    src.write_text("{}", encoding="utf-8")
    with pytest.raises(SystemExit, match=SAID):
        maker.main(src, tmp_path / "out.json")
    assert not (tmp_path / "out.json").exists()


def test_the_question_counts_refuse_a_short_answer(monkeypatch):
    import design_checker.__main__ as worker
    from rule_format import published
    counts = _tool("question_counts")
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: [])
    monkeypatch.setattr(worker, "answer", lambda request: {"ok": True, "result": {"rows": [], **SHORT}})
    with pytest.raises(SystemExit, match=SAID):
        counts.answered({})


def test_the_revit_result_comparison_refuses_a_short_result(monkeypatch, tmp_path):
    compare = _tool("compare_check_result")
    monkeypatch.setattr(compare, "result_of", lambda path, model=None: {"rows": [], **SHORT})
    out = tmp_path / "comparison.yaml"
    with pytest.raises(SystemExit, match=f"the add-in's result is {SAID}"):
        compare.main(["four_unit_apartment", str(tmp_path / "log.jsonl"), "--out", str(out)])
    assert not out.exists()


def test_the_near_limit_answer_is_not_made_from_a_short_answer(monkeypatch, tmp_path):
    near = _tool("make_near_limit_answer")
    source, out = tmp_path / "four_unit.json", tmp_path / "near.json"
    source.write_text(json.dumps({"ok": True, "result": {"view": {"items": []}, **SHORT}}), encoding="utf-8")
    monkeypatch.setattr(near, "SOURCE", source)
    monkeypatch.setattr(near, "OUT", out)
    monkeypatch.setattr(near, "REPO", REPO)
    monkeypatch.setattr(sys.stdout, "reconfigure", lambda **k: None, raising=False)
    with pytest.raises(SystemExit, match=SAID):
        near.main()
    assert not out.exists()
