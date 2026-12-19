"""The certificates a caller checks together share one memo (published._read's: egress.laws passes one for a place and
every law it inherits), so each file is hashed and each folder listed once, a cited law's files and the shared files
too (_folder_inputs). The same answers as each certificate checked on its own, and a memo is never kept past its
call: a file that appears after it is found by the next."""

from rule_format import published
from rule_format.rulebook import REPO

NL = chr(10)


def test_every_certificate_checked_with_one_memo_answers_as_checked_alone():
    folders = published.published_folders(REPO)
    assert len(folders) > 5
    memo = {}
    for folder, book in folders:
        assert published.frozen(folder, book, memo=memo) == published.frozen(folder, book), (folder, book)
        assert published._folder_inputs(folder, REPO, memo) == published._folder_inputs(folder, REPO), folder
    assert any(k[0] == "files" for k in memo) and any(k[0] == "shared" for k in memo)


def test_a_file_that_appears_after_a_memo_is_found_by_the_next_check(tmp_path):
    """A new file in a law folder, or in the shared files, makes its certificate stale: with a fresh memo (the next
    laws() call) it is seen; within one memo the listing is the one taken (as ensure()'s look has always been)."""
    repo = tmp_path / "repo"
    folder = repo / "regulations/jurisdictions/x/y"
    (folder / "3_section_labels").mkdir(parents=True)
    (folder / "3_section_labels" / "a.yaml").write_text("x: 1" + NL, encoding="utf-8")
    (repo / "docs/research").mkdir(parents=True)
    (repo / "regulations/topics.yaml").write_text("x: 1" + NL, encoding="utf-8")
    memo = {}
    before = published._folder_inputs(folder, repo, memo)
    assert before == {"regulations/jurisdictions/x/y/3_section_labels/a.yaml", "regulations/topics.yaml"}
    (folder / "3_section_labels" / "b.yaml").write_text("x: 1" + NL, encoding="utf-8")
    (repo / "docs/research/c.md").write_text("x" + NL, encoding="utf-8")
    assert published._folder_inputs(folder, repo, memo) == before
    assert published._folder_inputs(folder, repo, {}) - before == {"regulations/jurisdictions/x/y/3_section_labels/b.yaml",
                                                                  "docs/research/c.md"}
