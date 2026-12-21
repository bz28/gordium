"""Chapter 29's labels (2025 Building Code of New York State, plumbing fixtures): a piece that states a requirement
is never labeled reference, since a reference piece is never listed as "not checked yet".

2902.1.1 is mostly how the fixture count is worked out, but its exception 2 adds a requirement ("each fixture
type shall be in accordance with ICC A117.1"), so it is a flag (review round 2, 2026-12-21).
"""

import yaml

from rule_format.rulebook import REPO

LABELS = (REPO / "regulations" / "jurisdictions" / "new_york" / "new_york_state_building" / "3_section_labels"
          / "gov.ny.building.2025.yaml")


def test_fixture_calculations_with_its_a117_requirement_is_a_flag():
    label = yaml.safe_load(LABELS.read_text(encoding="utf-8"))["labels"]["2902.1.1"]
    assert label["label"] in {"rule", "flag"}
    assert "ICC A117.1" in label["reason"]
    assert label["sources"][0]["quote"].startswith("In such multiple-user facilities")


def test_scope_requiring_section_1210_is_a_flag():
    """2901.1 is the chapter's scope, but it also requires toilet and bathing rooms built by Section 1210 (not brought
    in), which no other piece carries: a flag, as 716.1's NFPA 80 and 713.1 are (review round 3, 2026-12-21)."""
    label = yaml.safe_load(LABELS.read_text(encoding="utf-8"))["labels"]["2901.1"]
    assert label["label"] in {"rule", "flag"}
    assert "Section 1210" in label["sources"][0]["quote"]
