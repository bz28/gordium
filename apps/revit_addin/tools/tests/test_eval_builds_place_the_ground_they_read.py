"""Every Revit eval build draws the spot-grade markers its own Project Information reads (GOD-218).

The reader reads only the set `Gordium: Ground from` names (SiteReader.Grade: "Spot grades" the plain markers,
"Finished spot grades" the finished ones, never both), and ModelBuild draws each `spot_grades` point as the set its
`finished` flag says. A build whose marks say one set while its data draws the other sends no ground at all in live
Revit: the twelve-unit eval said Finished spot grades over four plain markers (GOD-218, comment 2). Plain code."""

from __future__ import annotations

import json
import re
from pathlib import Path

import pytest
import yaml

REPO = Path(__file__).resolve().parents[4]
MARKS_CS = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
# Ground from's words and the grade_from each sends, read from the add-in (never retyped)
GROUND_WORDS = dict(re.findall(r'\("([^"]+)", "(spot|finished_spots)"\)', MARKS_CS))
BUILDS = sorted(p.parent for p in (REPO / "test_data").rglob("revit_build_data.json") if (p.parent / "eval_marks.yaml").exists())


def _ground_from(folder: Path) -> str | None:
    marks = yaml.safe_load((folder / "eval_marks.yaml").read_text(encoding="utf-8"))
    said = [e["value"] for e in marks.get("project_information") or [] if e.get("mark") == "Gordium: Ground from"]
    assert len(said) <= 1, folder
    return said[0] if said else None


def test_the_words_are_the_add_ins_two():
    assert GROUND_WORDS == {"Spot grades": "spot", "Finished spot grades": "finished_spots"}
    assert BUILDS, "no eval build with its marks found"


@pytest.mark.parametrize("folder", BUILDS, ids=lambda p: p.name)
def test_the_markers_drawn_are_the_set_ground_from_reads(folder):
    spots = json.loads((folder / "revit_build_data.json").read_text(encoding="utf-8")).get("spot_grades") or []
    word = _ground_from(folder)
    if word is None:
        assert not spots, f"{folder.name}: spot grades drawn, but Ground from names no set: they are never read"
        return
    finished = GROUND_WORDS[word] == "finished_spots"
    read = [s for s in spots if bool(s.get("finished")) == finished]
    assert read, f"{folder.name}: Ground from says {word}, but the build draws none of that set: no ground is sent"
    assert len(read) == len(spots), f"{folder.name}: the build draws markers of the set Ground from doesn't read"
