# What to check first: topics before results (2026-12-04)

**Purpose:** why the Revit pane now asks, on a project's first check, which topics (check sets) to see first, how it works out which apply, and the safety rules that keep the choice from ever reading as a pass.\
**For:** engineers changing the first-check card, the check sets or what the pane does with them; Ben; reviewers of the three PRs.\
**Kept current by:** the engineer who changes the card, which topics it ticks, or how a topic is said to apply, in that same PR.

The design Ben approved on 2026-12-04 ("sg can you start building then autonomously following procedures"): the Blob page "Gordium: choose what to check, and in what order", with its mockups (the boards "In Revit: what applies", "Questions for your topics", "Results in your order", "Reorder and move on"). The problem, in the needs-review audit's numbers ([2026-11-29](../audits/2026-11-29_needs_review_audit.md)): the four-unit apartment shows 1,192 results needing review with nothing filled in, 543 with every Setup fact stated. The [check sets](2026-11-29_check_sets.md) already sort every rule into 15 topics, but the topic choice was reachable only after the first check, from the code menu, so the first thing an architect saw was the whole flood.

## Decisions

1. **The first check opens on "What should Gordium check first?"** (PR 1). When Project Information keeps no check-set choice yet (`Gordium: Check sets` blank or missing: `CheckFirst.Asks`), the pane shows a card instead of the results. The check itself has already run every rule; the card is made from that check's own answer (`CheckFirst.Of`). Confirming (Show results, or Show every topic) keeps the choice on Project Information exactly as the code menu does, and lists the results for it. Every later check uses the kept choice; the code menu changes it. A choice once kept, any choice including every topic, is never asked again; a teammate's choice, kept in the model, counts.
2. **A topic applies when any of its results is other than "doesn't apply".** A result in review counts: Gordium can't rule the topic out until it is settled. Its one-line reason names where its results are in the code and what came of them ("BCNYS 1031: 18 need review"). A topic that doesn't apply is listed folded, never dropped, with why: its results' own commonest reason, or, with no result at all, that none of its rules ran and which code Gordium checks the building under, from the answer's code choice ("…under the 2025 Residential Code of New York State (RCNYS R101.2)"). Each topic says how many of its rules gave a result.
3. **Ticked at first: design development.** Ben's brief named it, and the design's own worked example is a house in design development. The presets are disjoint (the check-sets decision, 4), so design development ticks only its own five topics; the schematic-design topics that apply are listed unticked, one tick away, and a fail in any of them is said on the card and listed with the results all the same. Considered and kept as the alternative: schematic design, since the pane's "next phase" suggestion walks forward from it; not chosen, because nothing in the code or the decisions says which phase a project is in at its first check, and Ben chose design development. It is one constant (`CheckFirst.FirstPreset`).
4. **Rejected: skipping the rules of topics that are off.** Reading the model is the slow part of a check, not working out the rules, so skipping buys no speed, and it would make a hidden fail possible. Rejected: asking the topic choice in the Setup form before any check: the card's reasons come from the check's own answer, which only exists after a check.

## Safety rules (each pinned by a test)

1. **The checker's answers don't change.** The card only reads the answer; nothing here is sent to the checker (`CheckFirstTests.The_card_changes_no_result`; the goldens are untouched).
2. **A fail is never hidden.** A fail in a topic left unticked is said on the card and listed with the results ("1 result fails in a topic you haven't ticked … It is listed all the same"), and the results' own off-fails line keeps it (`CheckFirstTests.A_fail_in_a_topic_left_unticked_is_said_to_show_all_the_same`).
3. **"Complies" only for the whole check.** With any topic off, the headline and the printed Summary say "Partial check" and never "complies", as the check-sets decision has it; the card says so at its foot.
4. **"Doesn't apply" always says why**, so the architect can see Gordium's reading of the building.

## Status

- **PR 1, the card (built):** `CheckFirst` (Gordium.Revit.Reading, tested in `CheckFirstTests`), `TopicsCardView` (the pane), `CheckSetsMark.AsksFirst`; the pane renders draw the card, its fold opened, a fail left unticked and Show results, for the four-unit and twelve-unit buildings.
