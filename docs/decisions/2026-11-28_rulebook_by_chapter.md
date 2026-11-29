# New York's Building Code rulebook: one file per chapter (2026-11-28)

**Purpose:** why the Building Code's rulebook is now kept in one file per chapter instead of one file, what stays exactly the same, and how a PR that still edits the one file is brought across.\
**For:** engineers drafting the Building Code's chapters; Ben (approved the change 2026-11-28); reviewers.\
**Kept current by:** the engineer who changes how a rulebook keeps its files (`rule_format/rulebook.py`, `RULE_FILES`), in that PR.

Revises decision 1 of [Chapter 7's plan](2026-11-26_ny_building_chapter_7.md) ("One rulebook file"), and the same decision in [Chapter 4's](2026-11-26_ny_building_chapter_4_egress.md) and [Chapter 9's](2026-11-27_ny_building_chapter_9.md) plans.

## Why

The Building Code's rulebook, `new_york_state_building/5_building_code_rules/drafted/general.yaml`, had grown to 47,461 lines and 814 rules (Chapters 3, 4, 5, 7, 9 and 10). Nearly every law PR edits it, and PRs merge one at a time: each time one lands, every other waiting PR had to merge main again, re-record, re-test and re-review (one to two hours, several times per PR). Keeping each chapter's block in book order (the old decision) was meant to let git merge them, but the blocks touch, and in practice they conflicted. Chapter 7's plan said a file per chapter "would need all four readers changed together and every fingerprint re-recorded: not worth it while three chapters are drafted at once". With five chapters in flight at once it is worth it.

## Decisions

1. **One rulebook, kept in files.** `drafted/general.yaml` keeps its own key (`district: general`) and lists its files in order, `rule_files:` (`general/chapter_03.yaml`, `chapter_04.yaml`, `chapter_05.yaml`, `chapter_07.yaml`, `chapter_09.yaml`, `chapter_10.yaml`); each file holds `rules:` and nothing else. Read whole (`rule_format.rulebook.load`, the one YAML reader), it is the same rulebook: its keys, and `rules` every file's rules one after another, in the listed order. So the readers keep working unchanged: validation, the coverage report, the review lists, the spreadsheet export, the tests. Only what works from bytes it hashed changed: the certificate and the checker (decision 5), the permit sheets' printed sha256, and two tests that parsed the file with plain `yaml` now read it with `load`.
2. **What stays exactly the same.** One published rulebook per law folder (`7_published_rulebooks/general.published.json`), the same 814 rules with the same ids in the same order, the same validation result, the same check answers. Proved when it was made: the rulebook read whole on main and on the branch is identical (all three state laws), each certificate's `result` is identical, and the goldens, the permit-sheet goldens and the seed session pass unchanged (the PR's test plan).
3. **Which file a rule goes in.** The chapter its section is in, from its id (ICC books number a section by its chapter: 308.5 is Chapter 3's, 1004.7 Chapter 10's). A rule drafted among a later chapter's rules stays there, so the order never changes, and its file's header names it: today only 407.4.2's Group I-2 sleeping-room travel rule, drafted with Chapter 10's Table 1017.2 (note a sends I-2 travel to 407.4), sits in `chapter_10.yaml`.
4. **No rule file is ever left out.** A YAML file in `general/` that `rule_files` doesn't list is a validation problem (its rules would never be read), so the law's certificate is refused and every one of its rows needs review, never a pass; a listed file that is missing, or holds anything but `rules:`, is refused the same way. The rulebook list (`rulebook_paths`) never takes a chapter file for a rulebook of its own. A rule id is unique across every file (validation runs over the rulebook read whole).
5. **The certificate holds every file.** Its `book` entry has the rulebook file's sha256 and, in order, each chapter file's path and sha256 (`rule_files`); a check takes its rules from exactly the bytes those hashes are of (`published.frozen`), so any file changed, added, removed or reordered since publishing makes the law's certificate stale (no rules, needs review). The permit sheets print the rulebook's sha256 over all its files (`rulebook_sha256`; a rulebook in one file prints its file's sha256, as before).
6. **Made by a script, run again before merging.** `python -m rule_format split <rulebook>` (`rule_format/split.py`) splits the one-file rulebook: each rule's lines are moved byte for byte, and it writes nothing unless the files read whole equal the one file exactly. Run on the latest main's one-file rulebook, it gives that rulebook in files, so the split PR is made again rather than merged by hand.
7. **Only where the problem is.** Only the Building Code's rulebook is split. New York's house code (115 rules) and Maine's (67) stay in one file each; Ithaca's zoning rulebooks were already one per district. Either can be split later with the same command.

## Bringing a PR across

A PR that edits the one-file `general.yaml` from before the split, in three steps, with no hand merge of the split:

1. Merge main as it was just before the split (the split merge's first parent), resolving the one file as before.
2. Merge the split commit. `general.yaml` conflicts (edited on the PR, replaced by the split): take the PR's one file (`git checkout --ours` the path, and remove any `general/` files the merge brought), run `python -m rule_format split` on it, `git add` the rulebook file and `general/`, and finish the merge. That one file already holds everything main had before the split, so its split is main's files plus the PR's rules.
3. Merge the rest of main as usual: from here on a PR edits its chapter's file and conflicts only where another PR changed the same chapter near the same rules.

## What else a law PR no longer edits by hand (2026-11-29)

The other lines every law PR edited, so that any two of them conflicted:

- **Counts.** How many rules and flags the rulebook holds, and how many pieces and numbers were read twice (and which readings differ), are written by `python -m section_labeling coverage` in each state law's coverage report (`6_coverage_report/<document>.md`, its header; a book not read a second time says so, never "agree"), and its `--check` keeps them current. The Building Code's README points there and states no total (Maine's and the house code's READMEs, which no law PR edits now, keep their own words). The four-unit apartment's tests count from the rulebook and `expected.yaml` (every rule worked out by hand; each building-wide flag it works out as needs review is one line), never a number typed in the test.
- **The README's long lines.** Its "Rules", "Brought in" and "References … not brought in" entries were each one line of up to 32,000 characters that every PR edited; each is now one line per part or item, in the same order and words, so PRs on different parts change different lines.
- **Generated files** (the coverage report, the review list) still change in every law PR: where two conflict, run the generator again.
