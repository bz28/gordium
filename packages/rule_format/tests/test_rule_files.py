"""A rulebook kept in files (rulebook.RULE_FILES: New York's Building Code, one file per chapter, 2026-11-28): read
whole it is one rulebook, its rules in the listed order; no rule file is ever left out unseen; and the split tool
(rule_format/split.py) gives exactly the one-file rulebook back, read whole.
"""

import hashlib
import re

import pytest
import yaml

from rule_format import split
from rule_format.rulebook import (REPO, RulebookError, load, read_rulebook, rule_files_problems, rulebook_paths,
                                  rulebook_sha256)

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
BOOK = NY / "5_building_code_rules/drafted/general.yaml"


def _rule(rid, kind="flag"):
    return (f"- id: {rid}\n  kind: {kind}\n  topic: uses\n  title: A title\n  examples:\n  - given: {{}}\n"
            f"    expect: needs_review\n  drafted_by: claude_code/claude-opus-5-5\n  status: draft\n")


def _kept(tmp_path, files: dict, listed: list[str]):
    book = tmp_path / "general.yaml"
    book.write_text("# a rulebook\ndistrict: general\nrule_files:\n" + "".join(f"- {n}\n" for n in listed),
                    encoding="utf-8")
    (tmp_path / "general").mkdir(exist_ok=True)
    for name, text in files.items():
        (tmp_path / "general" / name).write_text(text, encoding="utf-8")
    return book


def test_read_whole_it_is_its_keys_and_every_files_rules_in_the_listed_order(tmp_path):
    book = _kept(tmp_path, {"chapter_10.yaml": "rules:\n" + _rule("general.bc_1004_7_a"),
                            "chapter_03.yaml": "# chapter 3\nrules:\n" + _rule("general.bc_308_5_a") + _rule("general.bc_308_6_b")},
                 ["general/chapter_03.yaml", "general/chapter_10.yaml"])
    got = load(book)
    assert list(got) == ["district", "rules"] and got["district"] == "general"
    assert [r["id"] for r in got["rules"]] == ["general.bc_308_5_a", "general.bc_308_6_b", "general.bc_1004_7_a"]
    assert rule_files_problems(book) == []
    assert list(read_rulebook(book)) == [book, tmp_path / "general/chapter_03.yaml", tmp_path / "general/chapter_10.yaml"]
    # the listed order is the rulebook's order
    book.write_text(book.read_text(encoding="utf-8").replace("- general/chapter_03.yaml\n- general/chapter_10.yaml",
                                                             "- general/chapter_10.yaml\n- general/chapter_03.yaml"),
                    encoding="utf-8")
    assert [r["id"] for r in load(book)["rules"]][0] == "general.bc_1004_7_a"


def test_no_rule_file_is_ever_left_out_unseen(tmp_path):
    """A rule file in the folder that rule_files doesn't list is a problem (its rules would never be read), and the
    rulebook list (rulebook_paths) never takes a rule file for a rulebook of its own."""
    book = _kept(tmp_path, {"chapter_03.yaml": "rules:\n" + _rule("general.bc_308_5_a"),
                            "chapter_04.yaml": "rules:\n" + _rule("general.bc_402_1_a")}, ["general/chapter_03.yaml"])
    assert any("chapter_04.yaml is in general/ but not in its rule_files" in p for p in rule_files_problems(book))
    assert rulebook_paths(tmp_path) == [book]
    # a rulebook in one file with such a folder beside it: every file there is a problem too
    book.write_text("district: general\nrules:\n" + _rule("general.bc_308_5_a"), encoding="utf-8")
    assert len(rule_files_problems(book)) == 2 and rulebook_paths(tmp_path) == [book]


@pytest.mark.parametrize("listed, files, said", [
    (["general/chapter_03.yaml", "general/chapter_09.yaml"], {}, "isn't there"),
    (["general/chapter_03.yaml", "general/chapter_03.yaml"], {}, "twice"),
    (["chapter_03.yaml"], {}, "isn't \"general/<file>.yaml\""),
    (["general/../general.yaml"], {}, "isn't \"general/<file>.yaml\""),
    (["other/chapter_03.yaml"], {}, "isn't \"general/<file>.yaml\""),
    (["general/chapter_03.yml"], {}, "isn't \"general/<file>.yaml\""),
    (["general/D:x.yaml"], {}, "isn't \"general/<file>.yaml\""),             # a drive on Windows: out of the folder
    (["general/c:chapter_03.yaml"], {}, "isn't \"general/<file>.yaml\""),
    (["general/Chapter_03.yaml"], {}, "isn't \"general/<file>.yaml\""),      # lowercase names only
    (["general/.chapter_03.yaml"], {}, "isn't \"general/<file>.yaml\""),
    ([], {}, "non-empty list"),
])
def test_a_rule_file_listed_wrongly_is_refused_never_skipped(tmp_path, listed, files, said):
    book = _kept(tmp_path, {"chapter_03.yaml": "rules:\n" + _rule("general.bc_308_5_a"), **files}, listed)
    with pytest.raises(RulebookError, match=re.escape(said)):
        load(book)
    assert any(said in p for p in rule_files_problems(book))


@pytest.mark.parametrize("text, said", [
    ("district: general\nrules:\n" + _rule("general.bc_308_5_b"), "nothing else"),
    ("rules: []\n", "non-empty list"),
    ("- id: x\n", "nothing else"),
])
def test_a_rule_file_holds_rules_alone(tmp_path, text, said):
    book = _kept(tmp_path, {"chapter_03.yaml": "rules:\n" + _rule("general.bc_308_5_a"), "chapter_05.yaml": text},
                 ["general/chapter_03.yaml", "general/chapter_05.yaml"])
    assert any(said in p for p in rule_files_problems(book)), rule_files_problems(book)


def test_rules_in_the_rulebook_file_and_in_rule_files_are_refused(tmp_path):
    book = _kept(tmp_path, {"chapter_03.yaml": "rules:\n" + _rule("general.bc_308_5_a")}, ["general/chapter_03.yaml"])
    book.write_text(book.read_text(encoding="utf-8") + "rules:\n" + _rule("general.bc_308_5_b"), encoding="utf-8")
    with pytest.raises(RulebookError, match="has rules of its own"):
        load(book)


def test_a_duplicate_id_across_files_is_a_problem(tmp_path):
    """Validation runs over the rulebook read whole, so one id in two chapter files is caught."""
    from rule_format.rulebook import Context, validate
    book = _kept(tmp_path, {"chapter_03.yaml": "rules:\n" + _rule("general.bc_308_5_a"),
                            "chapter_04.yaml": "rules:\n" + _rule("general.bc_308_5_a")},
                 ["general/chapter_03.yaml", "general/chapter_04.yaml"])
    ctx = Context.for_jurisdiction(NY)
    assert "general.bc_308_5_a: duplicate id" in validate(load(book), ctx)


def test_the_rulebooks_sha256_is_of_every_file_and_their_order(tmp_path):
    """A rulebook in one file: its file's sha256 (so every one-file rulebook's printed sha256 is as it was). Kept in
    files: changed by any file's bytes and by their order."""
    one = tmp_path / "one.yaml"
    one.write_text("district: one\nrules:\n" + _rule("one.a"), encoding="utf-8")
    assert rulebook_sha256(one) == hashlib.sha256(one.read_bytes()).hexdigest()
    book = _kept(tmp_path, {"chapter_03.yaml": "rules:\n" + _rule("general.bc_308_5_a"),
                            "chapter_04.yaml": "rules:\n" + _rule("general.bc_402_1_a")},
                 ["general/chapter_03.yaml", "general/chapter_04.yaml"])
    first = rulebook_sha256(book)
    (tmp_path / "general/chapter_04.yaml").write_text("rules:\n" + _rule("general.bc_402_1_a", "rule"), encoding="utf-8")
    second = rulebook_sha256(book)
    book.write_text(book.read_text(encoding="utf-8").replace("chapter_03.yaml\n- general/chapter_04",
                                                             "chapter_04.yaml\n- general/chapter_03"), encoding="utf-8")
    assert len({first, second, rulebook_sha256(book)}) == 3


WHOLE = ("# The rulebook's own comment.\ndistrict: general\nrules:\n" + _rule("general.bc_308_5_a")
         + "# ---- Chapter 4 (special detailed requirements): the sections that change the means\n"
           "# of egress, in book order ----\n" + _rule("general.bc_402_1_a") + "  notes: '# not a comment'\n"
         + _rule("general.bc_table_402_2_b") + "# ---- end of Chapter 4 ----\n" + _rule("general.bc_1004_7_a")
         + "# a note on the next rule\n" + _rule("general.bc_407_4_2_kept") + _rule("general.bc_1006_2_1_b"))


def test_the_split_gives_the_one_file_rulebook_back_read_whole_and_moves_each_rule_as_it_is(tmp_path):
    """Each rule's lines move byte for byte into its chapter's file; a chapter's marker becomes its file's header; a
    rule drafted among a later chapter's rules (407.4.2 among Chapter 10's) stays there, named in the header, so the
    order never changes; and the files read whole are the one-file rulebook exactly."""
    book = tmp_path / "general.yaml"
    book.write_text(WHOLE, encoding="utf-8")
    whole = yaml.safe_load(WHOLE)
    written = split.write(book)
    assert [p.name for p in written] == ["chapter_03.yaml", "chapter_04.yaml", "chapter_10.yaml", "general.yaml"]
    assert load(book) == whole and rule_files_problems(book) == []
    four = (tmp_path / "general/chapter_04.yaml").read_text(encoding="utf-8")
    assert four.startswith("# Chapter 4 (special detailed requirements): the sections that change the means\n"
                           "# of egress, in book order\n")
    assert "end of Chapter 4" not in four and _rule("general.bc_402_1_a") + "  notes: '# not a comment'\n" in four
    ten = (tmp_path / "general/chapter_10.yaml").read_text(encoding="utf-8")
    assert "general.bc_407_4_2_kept" in ten.split("\nrules:\n")[0]            # named in its header
    assert "# a note on the next rule\n" + _rule("general.bc_407_4_2_kept") in ten
    assert book.read_text(encoding="utf-8").startswith("# The rulebook's own comment.\n")
    # run again on the rulebook now kept in files: refused, nothing written
    with pytest.raises(split.SplitError, match="already kept in files"):
        split.write(book)
    # run again on a newer one-file rulebook: the folder's old files go first (no file left over from the last split)
    book.write_text(WHOLE.replace(_rule("general.bc_308_5_a"), ""), encoding="utf-8")
    assert [p.name for p in split.write(book)] == ["chapter_04.yaml", "chapter_10.yaml", "general.yaml"]
    assert sorted(p.name for p in (tmp_path / "general").iterdir()) == ["chapter_04.yaml", "chapter_10.yaml"]
    assert load(book)["rules"] == whole["rules"][1:]


def test_a_rule_whose_id_names_no_section_stops_the_split(tmp_path):
    book = tmp_path / "general.yaml"
    book.write_text("district: general\nrules:\n" + _rule("general.something_else"), encoding="utf-8")
    with pytest.raises(split.SplitError, match="no section number"):
        split.write(book)
    assert not (tmp_path / "general").exists()


def test_new_york_building_codes_rulebook_is_one_file_per_chapter_each_with_its_chapters_rules():
    """The rulebook as committed: one file per chapter, in chapter order, each holding only its chapter's rules but
    those its header names as kept where they were drafted; and nothing wrong with how it keeps them."""
    assert rule_files_problems(BOOK) == []
    files = list(read_rulebook(BOOK))[1:]
    chapters = [int(p.stem.split("_")[1]) for p in files]
    assert [p.name for p in files] == [f"chapter_{c:02d}.yaml" for c in chapters] and chapters == sorted(set(chapters))
    for path, chapter in zip(files, chapters):
        text = path.read_text(encoding="utf-8")
        kept = re.findall(r"general\.bc_\w+", " ".join(line for line in text.split("\nrules:\n")[0].splitlines()))
        for rule in load(path)["rules"]:
            assert split.chapter_of(rule["id"]) == chapter or rule["id"] in kept, (path.name, rule["id"])
