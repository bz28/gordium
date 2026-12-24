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
4. **It never appears where a measured check could have decided.** It comes only from a flag's `met_when`, or from a
   rule's pass that the stated facts alone settle. The rule format refuses a `met_when`:
   - on a rule, or on a flag that keeps a drafted check (a check decides from the model; a rule's pass resting on a
     statement alone is found result by result instead: "Passes that rest on a statement alone" below);
   - on a rule for each part (a part's measures come from the model);
   - that reads any measure whose record lacks `stated: true`. Only facts the architect states and Gordium never
     measures or works out from the model carry it. Today that is nine building facts in the Building Code's
     `proposed_measures.yaml`: `manual_fire_alarm_system`, `smokeproof_enclosures`, `emergency_voice_alarm_system`,
     the three sprinkler systems `sprinklered_903_3_1_1`, `_2` and `_3` (from the stated sprinkler system and, for
     13R, its stated limits), `standpipe_class_i` and `standpipe_class_iii` (from the stated standpipe system), and
     `occupancy_group` (from the stated groups). None is one the rooms can set (`assembly_spaces`,
     `stages_or_platforms`… are not marked, and a test keeps it so).
   - on a flag with no worked example that is met and none that needs review;
   - that reads no provided fact, or that holds on a classification alone (a group setting with every provided fact
     unknown).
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
  1009.6 and 1009.6.2 (#308: they bind a required area of refuge, which 1009.3.3 and 1009.4.2's exception 2 require
  of no sprinklered building), 1009.7.2, 1009.7.4, 1013.2. A sprinklered building needs none of those things.
- 1023.12 where the building is stated not a high-rise, not underground and not aircraft-related (#312): none of the
  three sections it sends to can require a smokeproof enclosure. Stated All, it is met as stated otherwise.
- 903.2.11.1.1: the openings' size matters only to a building relying on openings instead of sprinklers.
- Every group, ADU, conversion and part-fact gate (who the rule is for).

## Passes that rest on a statement alone (decided 2026-11-30, the follow-up PR)

The coordinator's decision: "Complies" means Gordium checked it from the model. A rule's pass that rests only on the
architect's statement reads "Met (as you stated)", quoting the statement. A pass that mixes measured figures with a
stated fact stays "Complies", with the stated fact in its reasons.

- **Provided or classification** (the coordinator, 2026-11-30). Each stated fact says which kind it is in the fact
  registry (`fact:` in `proposed_measures.yaml`, validated by `python -m rule_format`).
  - *Provided*: something the architect says the building has, such as a sprinkler system, a standpipe class, a
    voice/alarm system, a manual fire alarm system or smokeproof enclosures. Only these can meet a requirement.
  - *Classification*: what kind of building it is, such as its occupancy groups. It decides whether a rule reaches
    the building and never meets it.

  A flag's met_when must read a provided fact. A pass that a classification settles stays "Complies", because the
  exemption is the code's own words. For example, a door stated under 50 in Group A or E still reads "complies"
  under 1010.2.8. (Since 2026-12-21, a rule a classification doesn't reach at all says so: 1010.2.8 doesn't ask
  panic hardware of Group R-2, so an R-2 apartment's doors read "doesn't apply", never "complies": the results
  correctness audit, GOD-103.)
- **Decided result by result, not rule by rule.** Each part's pass is checked again (`each_part._met`): would the
  rule's check hold on the stated facts alone, with every measured value and every other fact unknown? (Unknown is
  handled as everywhere else, by three-valued logic: true whatever those are.) The stated facts are those marked
  `stated: true` (`code_scope.STATED`, one list with the rule format's: a test keeps them the same).
  - **Met as stated:** the check holds on the stated facts alone, and it doesn't hold without the provided ones
    (the model and the classifications alone don't settle it). For example, 903.2.8 on a stated NFPA 13 system,
    905.3.1 on a stated Class III standpipe, or Table 1020.2's I-4 row on a stated NFPA 13 system with the corridor's
    rating not measured.
  - **Stays "Complies":**
    - A classification settles it: the pass holds on the groups, the measured values and the facts not stated, with
      no provided fact. For example, 1010.2.8 on a Group A building's door stated under 50.
    - The pass needs a measured value. For example, the I-4 row with no sprinkler system and a measured 1-hour rating.
    - The model proves the pass on its own: the part's measured values and the facts not stated settle it. For
      example, the I-4 row with NFPA 13 stated and a measured 1-hour rating (review round 2).

  First review round: deciding by rule ("a check that reads only stated facts") missed Table 1020.2's mixed rows, which
  pass on the stated sprinkler system alone in some designs.
- **Only a pass is relabelled,** never a fail or a needs review, and only with its statement. The rule's applies_when
  and review_when come first, exactly as before. A met part shows no "how far" figure, because no measurement decided
  it. An NFPA 13R system's pass quotes the limits it counts within too: the stories above grade plane, and "13R
  heights within limits = Yes".
- **Work on an existing building:** the guard turns a rule's pass to needs review. It turns a pass met as stated the
  same way (`existing_work._as_pass`), so no row moves from needs review to settled. A flag's met is left alone, as its
  not applicable was.
- **Four more facts are `stated: true`:** `sprinklered_903_3_1_2` (NFPA 13R, counted only where its limits are stated
  within), `sprinklered_903_3_1_3` (NFPA 13D), `standpipe_class_i` and `standpipe_class_iii`. Each is worked out
  only from stated facts.
- **How we know:** `packages/design_checker/tests/test_met_as_stated_passes.py` walks every rule whose check reads a
  stated fact (72) through the checker's own path, with and without the stated list.
  - It covers each group, with the facts the rule's applies_when and check read (yes, no or not stated) and its
    part's measures, each by its kind. Settings are streamed and, past 81 per group, sampled with a fixed seed. It is
    bounded: at most 12 names per rule and 81 settings per group (measured at about 6 minutes and 200 MB,
    2026-11-29; it was run under an outside memory and time guard, which the test itself doesn't have).
  - Every row and every rule answer is the same, but for a pass. A pass becomes met exactly where the check holds on
    the stated facts alone, doesn't hold without the provided ones, and the statement is quoted.
  - It also pins the I-4 row both ways, the 13R quote, a met part's words, and the existing-building guard.

## What else is unchanged

- Work on an existing building (`existing_work.py`) turns the Building Code's passes and fails into needs review. A
  flag's met row is left as a not-applicable row was before. It is the architect's statement about the building, and
  the Existing Building Code's own flags show for the work. A rule's pass met as stated is turned like any pass
  (above).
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
