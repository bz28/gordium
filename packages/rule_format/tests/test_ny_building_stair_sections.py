"""GOD-132: the special doors and stair sections brought in (1010.3 to 1010.5.4, the rest of 1011) are each a
person's check; two are set aside by a fact (review round 1): security grilles (1010.3.4, Groups B, F, M and S) and
the stairway to the roof (1011.12, four or more stories above grade plane). Never "doesn't apply" on a fact not known:
a group or story count not stated (or only a reading not yet confirmed, which the checker never gives as a fact) keeps
the row to review (orchestrator, 2026-12-21)."""

import pytest

from rule_format.rulebook import REPO, Context, load, outcome

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULES = {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]}
ALLOWED = Context.for_jurisdiction(NY).allowed()
GRILLES, ROOF = "general.bc_1010_3_4_security_grilles", "general.bc_1011_12_stairway_to_roof"


@pytest.mark.parametrize("values", [{}, {"occupancy_group": None}])
def test_security_grilles_show_while_the_group_isnt_known(values):
    assert outcome(RULES[GRILLES], values, ALLOWED) == "needs_review"


@pytest.mark.parametrize("group, want", [("R-2", "not_applicable"), ("I-4", "not_applicable"), ("B", "needs_review"),
                                         ("M", "needs_review"), ("S-1", "needs_review"), ("mixed", "needs_review")])
def test_security_grilles_only_in_groups_b_f_m_and_s(group, want):
    assert outcome(RULES[GRILLES], {"occupancy_group": group}, ALLOWED) == want


@pytest.mark.parametrize("values", [{}, {"stories_above_grade_plane": None}])
def test_the_stairway_to_the_roof_shows_while_the_story_count_isnt_known(values):
    assert outcome(RULES[ROOF], values, ALLOWED) == "needs_review"


@pytest.mark.parametrize("stories, want", [(3, "not_applicable"), (4, "needs_review"), (7, "needs_review")])
def test_the_stairway_to_the_roof_only_at_four_stories_or_more(stories, want):
    assert outcome(RULES[ROOF], {"stories_above_grade_plane": stories}, ALLOWED) == want


def test_every_new_piece_is_a_flag_that_never_passes():
    """Each new row is a person's check: never a pass, whatever is stated."""
    new = [r for rid, r in RULES.items() if rid.startswith(("general.bc_1010_3", "general.bc_1010_4",
                                                            "general.bc_1010_5", "general.bc_1011_4",
                                                            "general.bc_1011_5_3", "general.bc_1011_5_5",
                                                            "general.bc_1011_7", "general.bc_1011_8",
                                                            "general.bc_1011_9", "general.bc_1011_10",
                                                            "general.bc_1011_12", "general.bc_1011_13",
                                                            "general.bc_1011_14", "general.bc_1011_15",
                                                            "general.bc_1011_16"))]
    assert len(new) == 38 and all(r["kind"] == "flag" for r in new)


# GOD-132's follow-up (its review, finding 1): 1011.5.4.1, nonuniform height risers, is brought in, labeled and a flag
NONUNIFORM = "general.bc_1011_5_4_1_nonuniform_height_risers"


def test_nonuniform_height_risers_are_brought_in_labeled_and_flagged():
    import json
    import yaml
    pieces = [json.loads(line) for line in (NY / "2_extracted_text/gov.ny.building.2025.sections.jsonl")
              .read_text(encoding="utf-8").splitlines()[1:]]
    piece = next((p for p in pieces if p["id"] == "1011.5.4.1"), None)
    assert piece and piece["lines"] == [[332, 54, 59]]                  # PDF p.332, lines 54 to 59
    labels = yaml.safe_load((NY / "3_section_labels/gov.ny.building.2025.yaml").read_text(encoding="utf-8"))["labels"]
    assert labels["1011.5.4.1"]["label"] == "flag"
    rule = RULES[NONUNIFORM]
    assert rule["kind"] == "flag" and rule["for_each"] == "stair"
    assert [(s["page"], s["lines"]) for s in rule["sources"]] == [(332, [54, 59])]
    assert rule["sources"][0]["quote"].startswith("1011.5.4.1 Nonuniform height risers.")


@pytest.mark.parametrize("values", [{}, {"occupancy_group": "R-2", "stories_above_grade_plane": 3},
                                    {"occupancy_group": "B", "sprinklered_903_3_1_1": True}])
def test_nonuniform_height_risers_never_pass(values):
    """A person's check whatever is stated: the model shows no sloping way at a flight, no riser varying along it and
    no marking stripe."""
    assert outcome(RULES[NONUNIFORM], values, ALLOWED) == "needs_review"
