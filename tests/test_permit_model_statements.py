"""The real permit models' statements (test_data/permit_models/): every building's file has what its README promises,
the same way in each, so a later comparison with Gordium's answers can read them all alike."""
from pathlib import Path

import pytest
import yaml

ROOT = Path(__file__).resolve().parents[1]
MODELS = ROOT / "test_data" / "permit_models"
FOLDERS = sorted(p for p in MODELS.iterdir() if p.is_dir())
WHERE = {"text", "sheet", "in_file"}


def _load(folder):
    return yaml.safe_load((folder / "statements.yaml").read_text(encoding="utf-8"))


def test_there_are_the_four_buildings_and_the_readme_names_each():
    readme = (MODELS / "README.md").read_text(encoding="utf-8")
    assert [p.name for p in FOLDERS] == ["288_linwood_ave", "365_connecticut", "385_rhode_island", "422_auburn_ave"]
    for folder in FOLDERS:
        assert f"`{folder.name}`" in readme and f"`{_load(folder)['model']['file']}`" in readme


@pytest.mark.parametrize("folder", FOLDERS, ids=lambda p: p.name)
def test_each_file_gives_the_model_the_place_the_edition_and_each_statements_words_and_where(folder):
    data = _load(folder)
    assert set(data) == {"model", "place", "code_edition", "statements", "not_stated"}
    assert data["model"]["file"].endswith(".rvt") and data["model"]["revit"]
    assert not any("client" in key.lower() for key in data["model"])          # project names only, never the client
    assert data["place"]["state"] == "New York" and data["place"]["city"] == "likely Buffalo, to confirm"
    assert "2010" in data["code_edition"]
    ids = [s["id"] for s in data["statements"]]
    assert len(ids) == len(set(ids)) and ids
    for s in data["statements"]:
        assert s["words"].strip() and s["topic"].strip(), s["id"]
        assert set(s["where"]) == WHERE and all(str(v).strip() for v in s["where"].values()), s["id"]
        assert s["where"]["in_file"].startswith("Partitions/"), s["id"]
    assert data["not_stated"]
