"""The real permit models' eval (test_data/permit_models/EVAL.md): each check request the add-in sent from a permit model
read in Revit 2027 (revit_check_site_request.json) replays on today's checker to the answer recorded with it
(gordium_result.yaml); and each Setup fact the eval stated is the permit set's own (setup_facts.yaml: every fact names
statements of statements.yaml, and its quote is their words). Plain code, no AI."""

from __future__ import annotations

import importlib.util
import json
import re
from pathlib import Path

import pytest
import yaml

REPO = Path(__file__).resolve().parents[4]
FOLDER = REPO / "test_data/permit_models"
_spec = importlib.util.spec_from_file_location("permit_model_eval", REPO / "apps/revit_addin/tools/evals/permit_model_eval.py")
tool = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(tool)

RECORDED = sorted((s, w) for s in tool.MODELS for w in tool.PASSES if (FOLDER / s / f"revit_request_{w}.json").exists())


def _words(text: str) -> str:
    return re.sub(r"\s+", " ", text).strip()


@pytest.mark.parametrize("slug", sorted(tool.MODELS))
def test_each_setup_fact_quotes_the_permit_sets_own_words(slug):
    statements = {s["id"]: _words(s["words"]) for s in
                  yaml.safe_load((FOLDER / slug / "statements.yaml").read_text(encoding="utf-8"))["statements"]}
    facts = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))
    assert facts["model"] == tool.MODELS[slug]
    for name, f in facts["facts"].items():
        cited = f["from"] if isinstance(f["from"], list) else [f["from"]]
        assert cited and all(c in statements for c in cited), (name, cited)
        for piece in _words(f["quote"]).split(" ... "):
            assert any(piece in statements[c] for c in cited), (name, piece)
    # a stand-in is said as one, never as the permit set's
    assert set(facts["stand_ins"]) == {"Gordium: Zone", "Gordium: Use"}
    assert all("stand" in v["why"] or "nearest" in v["why"] or "word for" in v["why"] for v in facts["stand_ins"].values())


@pytest.mark.parametrize("slug", sorted(tool.MODELS))
def test_the_check_requests_send_the_stated_facts_anyway(tmp_path, slug):
    facts = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))
    after = tool.check_request(slug, tmp_path, "after_setup")
    assert after["anyway"] is True and after["model"].endswith(f"{slug}_2027.rvt")
    assert after["marks"] == {**{k: v["value"] for k, v in facts["stand_ins"].items()},
                              **{k: v["value"] for k, v in facts["facts"].items()}}
    assert not set(after["marks"]) & set(facts.get("left_blank") or {})
    # as received: only the zone, without which nothing is sent; the same model, the same anyway
    received = tool.check_request(slug, tmp_path, "as_received")
    assert received == {**after, "marks": {"Gordium: Zone": facts["stand_ins"]["Gordium: Zone"]["value"]}}
    u = tool.upgrade_request(slug, tmp_path)
    assert u["marks"] == [] and u["save_as"].endswith(f"{slug}_2027.rvt") and u["model"].endswith(f"{slug}_original.rvt")


def test_every_model_is_recorded_in_both_passes():
    assert RECORDED == sorted((s, w) for s in tool.MODELS for w in tool.PASSES)


@pytest.fixture(scope="module", params=RECORDED, ids=lambda p: f"{p[0]}-{p[1]}")
def replay(request):
    slug, which = request.param
    sent = json.loads((FOLDER / slug / f"revit_request_{which}.json").read_text(encoding="utf-8"))
    return slug, which, sent, tool.answer(sent)


def test_the_recorded_request_replays_to_the_recorded_answer(replay):
    slug, which, _, result = replay
    recorded = yaml.safe_load((FOLDER / slug / f"gordium_result_{which}.yaml").read_text(encoding="utf-8"))
    assert tool.digest(result) == recorded


def test_the_recorded_request_is_only_gordiums_read(replay):
    """What is committed is what the add-in sent the checker (the site, the facts, the interior), sent anyway with the
    Setup facts: never a file path of the laptop's, and the facts as setup_facts.yaml states them."""
    slug, which, sent, _ = replay
    assert set(sent) == {"id", "cmd", "protocol", "site", "facts", "interior"}
    text = json.dumps(sent)
    assert "C:\\\\" not in text and "Users" not in text
    facts = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))
    assert sent["facts"]["zone"] == facts["stand_ins"]["Gordium: Zone"]["value"]
    if which == "as_received":          # nothing of the Setup facts: what Gordium knows on its own
        assert "use" not in sent["facts"]
        assert not set(sent["interior"].get("building") or {}) & {
            "occupancy_groups", "sprinkler_system", "existing_building_work", "change_of_occupancy"}
        return
    assert sent["facts"]["use"] == facts["stand_ins"]["Gordium: Use"]["value"]
    groups = [g.strip() for g in facts["facts"]["Gordium: Occupancy groups"]["value"].split(",")]
    assert sent["interior"]["building"]["occupancy_groups"] == groups
    assert sent["interior"]["building"]["sprinkler_system"] == "none"
