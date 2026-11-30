# "Met (as you stated)": a requirement a fact the architect states meets (2026-11-30)

**Purpose:** how Gordium shows a requirement the architect's own statement meets, which rules do it, and how the rule format keeps it from standing in for a measured check.\
**For:** engineers adding rules or marks; reviewers; Ben.\
**Kept current by:** the engineer who adds a met_when or a `stated: true` fact, in the same branch.

Decided by Ben (founder), 2026-11-30: show "Met (as you stated)", distinct from "Complies", because Gordium didn't
verify it and the architect is responsible for it.

## The problem

When an architect states a fact that satisfies a requirement, the row read "Doesn't apply". For example,
`Gordium: Manual fire alarm system = Yes` set 907.2.9.1 aside, and `Gordium: Smokeproof enclosures = All` set 1023.12
and 403.5.4 aside. That reads as if Gordium ignored the rule. The requirement does apply; the architect says it is met.

## The decision

1. **A new result, "Met (as you stated)".** Its status word is `met_as_stated`. Every row quotes the statement
   it rests on, in the mark's words: "Met (as you stated). You stated: Manual fire alarm system = Yes. Gordium doesn't
   check this; it rests on your statement."
2. **It is settled, but it is never a pass.** It is counted with the settled results, but under its own words ("2
   comply · 1 met (as you stated)"). It is folded with what complies, under a heading that names it ("Complies,
   met (as you stated) or not applicable"). It has its own look: a ticked box in the marked colour, never the
   pass green. It never makes a check comply: like "not applicable", the overall state doesn't count it. A check
   whose rows are all "complies" or "met" still complies, exactly as before, when those rows read "not applicable". A
   code section holding one is never shown green. Where results are ranked by caution, it comes after needs review
   and before complies: the architect's word alone is never kinder than what Gordium checked.
3. **Permit sheets print `MET (STATED BY THE ARCHITECT)`.**
4. **It never appears where a measured check could have decided.** It comes only from a `met_when`: a flag's, or the
   check of a rule that reads only stated facts. The rule format refuses a `met_when`:
   - on a flag that keeps a drafted check, or a flag for each part (a part's measures come from the model);
   - on a rule, unless it is the rule's check word for word and that check reads only stated facts (see "Passes
     that rest on a statement alone" below);
   - that reads any measure whose record lacks `stated: true`. Only facts the architect states and Gordium never
     measures or works out from the model carry it. Today that is nine building facts in the Building Code's
     `proposed_measures.yaml`: `manual_fire_alarm_system`, `smokeproof_enclosures`, `emergency_voice_alarm_system`,
     the three sprinkler systems `sprinklered_903_3_1_1`, `_2` and `_3` (from the stated sprinkler system and, for
     13R, its stated limits), `standpipe_class_i` and `standpipe_class_iii` (from the stated standpipe system), and
     `occupancy_group` (from the stated groups). None is one the rooms can set (`assembly_spaces`,
     `stages_or_platforms`… are not marked, and a test keeps it so).
   - on a flag with no worked example that is met and none that needs review.
5. **Outcome order** (`rulebook.outcome`): applies_when false → not applicable; met_when true → met as stated; a flag →
   needs review; and so on as before. If applies_when can't be worked out but met_when is true, the result is met:
   the old set-aside "applies and not met" was false there too, so nothing moves between needs review and settled. A
   met_when that can't be worked out (a fact blank) is never met.
6. **Never met without its statement.** A row whose statement can't be quoted needs review (`egress._flag_item`), and
   the Revit add-in reads `met_as_stated` without a reason as needs review (`Verdicts.OfRow`), as it reads a
   reason-less "not applicable".
7. **The Setup still asks the fact.** A blank fact that a met_when reads still waits on its Setup question
   (`rulebook.set_aside_when`: applies_when and not met_when, the one formula `egress._waiting_facts` reads).

## Which set-asides are "met", and which stay "not applicable"

Every set-aside that read a stated fact was walked: a set-aside that is "met" says the requirement is to have the
thing the architect states. One that stays "not applicable" says the requirement doesn't reach this building, or an
exception spares it.

**Met as stated (14 flags):**

| Flag | met_when | Why it is "met" |
|---|---|---|
| 907.2.1 (Group A), 907.2.2 (B), 907.2.4 (F), 907.2.7.1 (M), 907.2.8.1 (R-1), 907.2.9.1 (R-2), 907.2.10.1 (S) | `manual_fire_alarm_system` (907.2.1: and one group, as before) | each requires only a manual fire alarm system activating notification per 907.5, which is what the mark states (#291) |
| 907.2.1.1 for a building of two or more groups | `emergency_voice_alarm_system` | it requires the alarm to signal through an emergency voice/alarm system per 907.5.2.2 |
| 1023.12, 403.5.4 | `smokeproof_enclosures` (All) | each requires interior exit stairways to be smokeproof enclosures (#301) |
| 903.2.11.1, 903.2.11.1.2, 903.2.11.1.3, 903.2.11.3 | `sprinklered_903_3_1_1` | each requires an automatic sprinkler system throughout (or in the story or basement), which a building stated sprinklered throughout per 903.3.1.1 has |

**Stay not applicable** (the rule doesn't reach the building, or an exception spares it):

- The standpipe flags on None or Class II (905.3.7, 905.4, 905.4.1, 905.4.2: they bind a system that isn't there, #291).
- 1023.12.1 and 1023.12.2 on None (a smokeproof enclosure's own requirements, where none can be required, #301).
- The Existing Building Code's chapter gates on the stated method, level, change of occupancy and shared exits (#302,
  #306). They say which chapters reach the work, not that anything is met.
- The sprinklered exceptions: Table 803.13's nonsprinklered rows, 705.9.5, 716.2.2.3, 1009.3.2, 1009.3.3, 1009.4.2,
  1009.7.2, 1009.7.4, 1013.2. A sprinklered building needs none of those things.
- 903.2.11.1.1: the openings' size matters only to a building relying on openings instead of sprinklers.
- Every group, ADU, conversion and part-fact gate (who the rule is for).

## Passes that rest on a statement alone (decided 2026-11-30, the follow-up PR)

The coordinator's decision: "Complies" means Gordium checked it from the model. A rule's pass that rests only on the
architect's statement reads "Met (as you stated)", quoting the statement. A pass that mixes measured figures with a
stated fact stays "Complies", with the stated fact in its reasons.

- **Which rules:** every rule whose check reads only `stated: true` facts. There are 15:
  - 903.2.1.1, 903.2.1.2, 903.2.1.3, 903.2.1.4, 903.2.3, 903.2.4, 903.2.5.1, 903.2.6, 903.2.7, 903.2.8 and 903.2.9, each on a stated sprinkler system;
  - 905.3.1, on a stated standpipe class;
  - 907.2.1.1 for one Group A, and 907.2.3, each on a stated voice/alarm system;
  - Table 1020.2's Group I-2 row, on a stated NFPA 13 system.

  Each carries a `met_when` that is its check, word for word. The format requires it: a rule whose check reads only
  stated facts and has no met_when is refused, so a new one can't slip in as "complies". A check that reads anything
  measured may not have one.
- **How:** only a pass is relabelled (`rulebook.met_as_stated`, and `each_part._met` for each part's row), never a
  fail or a needs review. The rule's review_when and its applies_when come first, exactly as before. A part's pass is
  relabelled only where its statement can be quoted; otherwise it stays as it was. A met part shows no "how far" (no
  measured figure decided it).
- **Work on an existing building:** the guard turns a rule's pass to needs review. It turns a pass met as stated the
  same way (`existing_work._as_pass`), so no row moves from needs review to settled. A flag's met is left alone, as its
  not applicable was.
- **Four more facts are `stated: true`:** `sprinklered_903_3_1_2` (NFPA 13R, counted only where its limits are stated
  within), `sprinklered_903_3_1_3` (NFPA 13D), `standpipe_class_i` and `standpipe_class_iii`. Each is worked out
  only from stated facts.
- **How we know:** `packages/design_checker/tests/test_met_as_stated_passes.py` walks each of the 15 rules through
  the checker's own path, with and without its met_when.
  - It covers each group, every fact it reads yes, no or not stated, and its part's measures.
  - Every row and every rule answer is the same, but for a pass, which is met exactly where the statement is quoted.
  - It also pins the format's guards, a met part's words, and the existing-building guard.

## What else is unchanged

- Work on an existing building (`existing_work.py`) turns the Building Code's passes and fails into needs review. A met
  row is left as a not-applicable row was before. It is the architect's statement about the building, and the
  Existing Building Code's own flags show for the work.
- An older add-in reads `met_as_stated` as needs review (a status word it doesn't know), never as a pass.

## How we know

- `packages/rule_format/tests/test_met_as_stated.py`: walks the 14 flags over every value of every fact they read.
  - Where the old applies_when set a flag aside, it is now not applicable or met; everywhere else nothing changed.
  - Met appears only where its met_when is worked out true.
  - Also pinned: the outcome order, the format's guards (a rule, a drafted check, a part, an unstated fact, the
    examples), and that only the architect's statements carry `stated: true`.
- `packages/design_checker/tests/test_met_as_stated_results.py`: covers the row and its quoted statement (one test per
  fact kind).
  - A row never says "met" without its statement.
  - The Setup still asks a blank fact.
  - Also pinned: the state, the summary line, the law's tiers and counts, and the permit sheet words.
- `apps/revit_addin/tests/Gordium.Revit.Reading.Tests/MetAsStatedTests.cs`: covers the pane's side.
  - It reads the word only with a reason, and gives it its own look and words.
  - It counts and places the row apart.
  - The Summary shows the statement.
