# Labelling: ask fewer escape and exit questions, then read what architects already write (2026-12-05)

**Purpose:** why Gordium stopped asking for an escape-opening or exit-door mark on every window and door, which elements it still asks about and why, and the safety rules every labelling change follows (this PR and the "read more Revit fields" PRs after it).\
**For:** whoever changes `model_measurement/interior/moot.py`, the Revit add-in's `MootMarks.cs` or the Setup checklist's escape and exit lines; the architects, for which marks Gordium no longer asks and the law it rests on.\
**Kept current by:** each PR that changes which marks are asked or which Revit field is read as a suggestion.\
**Approved:** Ben, 2026-12-04 (design doc "Choose what to check", section 10: "Labelling order: narrow the questions first, then read more Revit fields") and 2026-12-05 ("ok sg go autonomous").

## The problem

Every window and door needed "Gordium: Escape opening" set Yes or No, and every door "Gordium: Exit door". One left blank anywhere, an unmarked closet door, and the measuring read **no** opening (or no door) at all, so every escape-opening rule (or every exit-door rule) needed review (`model_measurement/interior/__init__.py`, `_given`). On the add-in's recordings:

| Building | Escape marks asked before → after | Exit-door marks asked before → after |
|---|---|---|
| Four-unit apartment (Revit, 2026-11-23) | 10 → 2 | 10 → 2 |
| Twelve-unit apartment (Revit test building) | 72 → 15 | 60 → 3 |
| 288 Linwood Ave (Europa, a house turned B&B) | 85 → 64 | 36 → 15 |

(`python apps/revit_addin/tools/evals/question_count.py`; blank marks only, a mark the architect set is never counted or dropped.)

## What Gordium does now

A **blank** mark is set aside, never asked, only where the law makes it moot. Everything else is asked as before.

| Mark | Not asked when | The law |
|---|---|---|
| Escape opening | the window or door is between two Rooms, neither of which is or may be outdoors | RCNYS R319.1: "Emergency escape and rescue openings shall open directly into a public way, or to a yard or court that opens to a public way." BCNYS 1031.2: "Such openings shall open directly into a public way or to a yard or court that opens to a public way, or to an egress balcony that leads to a public way." An opening into another room opens to none of these. |
| Escape opening (set aside by the check only; the Setup checklist still asks it) | the window or door is in one Room marked **not** a sleeping room, **and** Project Information is ticked: under the house law "no basements", "no habitable attics" and "no sleeping lofts"; under the Building Code "no basements" alone (since 2026-12-21, GOD-94). Each claim sent as a fact, never a reading to confirm | RCNYS R319.1: "Basements, habitable attics, the room to which a sleeping loft is open, and every sleeping room shall have not less than one operable emergency escape and rescue opening." BCNYS 1031.2 names only "Basements and sleeping rooms below the fourth story above grade plane", no attic or loft. Without the ticks its law needs, the room may be a basement (or, in a house, an attic), so it is asked. |
| Exit door (the house's required egress door, R318.2) | the door is between two Rooms, neither of which is or may be outdoors | The required egress door opens to the outside. The house rules already read it so (`general.r318_3_1_egress_door_given_as_exterior_door`: an egress door not given as an exterior door needs review), and the law says it in words: RCNYS 2025 R318.1 (gov.ny.residential.2025.pdf, p. 99, the copy sources.yaml fingerprints, sha256 36490d8c…, read 2026-12-06): "The required egress door shall open directly into a public way or to a yard or court that opens to a public way." The same sentence as the IRC's R311.1 since 2015 (ICC, *2015 IRC Significant Changes*, p. 62). |

"Between two Rooms": Revit's From Room and To Room, both drawn Rooms (placed, on the plan, each once), and different, sent as `between_rooms` (a door's `sides`, where the Building Code's route reader gives them too, must name the same two). "May be outdoors": the route reader's outdoor words (porch, balcony, deck, terrace, by root) or wider ones a Room drawn outside may be named (patio, lanai, veranda, loggia, breezeway, carport, stoop, court, yard, garden, roof, exterior, outdoor, outside, gallery, pergola, gazebo, screen; and, from the labelling eval of 2026-12-06, a window well or other "well" as a word of its own, an areaway, a bulkhead, "Ext." as a word of its own, a walkway, a sidewalk, a fire escape: a basement bedroom's escape window opens into its well), in its name or its Gordium: Function.

The checker decides this itself, from what the add-in sends (`model_measurement/interior/moot.py`, the one source of truth). The add-in's Setup checklist only chooses what to ask (`MootMarks.cs`: between two rooms only), and errs towards asking: if it ever hides a mark the checker still needs, the checker's result still asks for it, as before, never a pass.

## The safety rules (for this and every labelling PR)

1. **A mark the architect set is always read as set.** Only a blank mark is ever set aside; an unreadable one (text, a number) is still a problem.
2. **Set aside only where the law makes the question moot,** with the quote. Where the model can't tell (a side with no Room, an unknown space, a Room drawn twice, a Room that may be outdoors, a Room whose sleeping mark isn't set, a missing tick), the mark is asked.
3. **Never kinder than the architect's No.** A mark set aside gives exactly the parts an answer No gives, except where every element of its kind is set aside: then the kind is unread (needs review, the `all_set_aside` stop), never "none", since the one to the outside may be drawn some other way (a curtain wall's door) (pinned on the three real recordings: `packages/design_checker/tests/test_moot_marks_real.py`). A No can only leave an element out of its own rows; it never adds a pass to another element's. R318.2's "one egress door per dwelling unit" reads only doors marked Yes, and fails when none is.
4. **Everything read from Revit is a suggestion until the architect clicks** (the PRs after this one): nothing becomes a fact without their Accept, and a missing, blank, odd or misspelt value is never read as a kinder fact.
5. **Hiding a question is never skipping a check.** Every rule still runs; a set-aside element is listed in the measuring's `set_aside` with its reason (never as a needs-review "marked but not checked" row: an architect's No gives none either), and the check shows them to the architect: one item per kind and law ("8 doors not asked as the exit door: not needed"), each element named with why, its status not applicable (shown, never counted, like a "has none" claim's item; the labelling eval, 2026-12-06: before, the list reached no one).

## Why each rule touched can't turn a review into a pass

| Rules | How the mark reaches them | Why setting a blank aside can't make a row pass |
|---|---|---|
| R319.x escape-opening rules (house), BCNYS 1031.3 to 1031.5 (building), per opening | an opening is a part only when marked Yes and in a sleeping room | a set-aside opening is the part a No gives: none. Its sleeping room's own rows count only openings within it; an opening between two rooms is within none. |
| R319.1 "every sleeping room has one" (`when_none: fail`), BCNYS 1031.2 per sleeping room | counts each sleeping room's openings | the counts read the openings within each sleeping room (`escape_openings.link`, by `within`); an opening set aside is within none, even marked Yes against the law: pinned on the three recordings. |
| R318.2 egress door, R318.3.1, BF103.2 (house), per door | a door is a part only when marked Yes | set aside reads as No; with no door marked Yes, R318.2 fails (its `when_none`), never passes; every door set aside: unread, needs review. |
| BCNYS 1015.8 window openings | reads the escape mark itself (`window_marked_escape`) | untouched: a blank mark there is still unmeasured, as before. |

## Reading what architects already write (the next PR)

Read from Revit, offered as suggestions on the Setup checklist and the Sleeping rooms tab, each saying what it is based on, written only by the architect's Accept (or the tab's Save of what it shows ticked) (`RevitNotes.cs`):

| Revit field | Suggests | Read only where |
|---|---|---|
| A room's name ("Bedroom 1", "BR 2", "Nursery", "Bdrms", "Guestroom") | Sleeping room Yes | one word list now (`SleepingRooms`), the Setup checklist, the tab and the marking list alike; a part-of-a-bedroom word ("Bedroom 2 closet") stops it |
| A room's **Occupancy**, then its **Department** | Sleeping room Yes; the room's Function (Table 1004.5); its Use (escape routes) | the room's name is blank or only a number or code ("101", "Room 101", "Rm 2B"; never a letter alone like "K" or an ordinal like "2nd"): a room named for itself ("Kitchen", "Dining", "Garage", "Laundry") is never overruled by a unit-wide field; each suggestion only from the whole field ("Bedroom", "Bedroom 2", "Sleeping room"; never a unit type "2BR Unit A" or a zone "Bedroom wing"); a Function or a Use only from the whole field ("Corridor", "Mechanical 2"), never a word inside it ("Residence Hall" is never a corridor, which routes leave out of the intervening-room count); a field that mentions a room word without being one whole ("Not a bedroom", "2BR Unit A") stops both fields, for all three |
| A window's **Comments**, its type's Comments, type name or family name: "EGRESS", "EERO", "escape" | Escape opening Yes (in a sleeping room, chosen over the largest window) | **an allowlist, the whole note**: a Comments note is the word, at most a noun (window, door, opening) and at most a tag ("EGRESS", "Egress window W-7", "EERO"); a type or family name is the word beside its operation, an operation code from a closed list (CW, DH, SH…) and anything with a digit ("CW 3040 EGRESS", "Egress-Casement"; never a short word: "No Egress" reads nothing); anything else ("NOT EGRESS", "Egress?", "egress, sill too high", "Egress (existing)") reads nothing, and a text of the element that mentions the word without being one of these stops all its texts (its own "NOT EGRESS" over a type named "EGRESS"); never on a fixed window, which can't open |
| A door's: "EGRESS" | Exit door Yes ("egress door" is R318.2's own term) | as above, and no text of it also calls it an escape opening |
| A door's: "EERO", "escape" | Escape opening Yes | as above |

Never read as a suggested No: a note never turns a mark kinder, and a window that opens and that the architect noted is never suggested No (a fixed one, which can't be an escape opening, keeps its usual No). With none of these fields written (every model recorded so far), the suggestions are exactly what they were. The marking list's test for a Room left unplaced that may be a sleeping room (it is then sent off the plan, its rows in review: the one place a Revit field reaches what is sent, always towards review) reads the same list, widened on purpose: any sleeping word in the name or the Occupancy or Department, even beside a part word.

A note that mentions the word but isn't read whole ("NOT EGRESS", "Non-egress", "Egress?", "EGRESS N/A") is the architect saying something else of the element: no rule suggests it Yes, as an escape opening or the exit door, not even the largest-window or door-to-the-outside rule (the labelling eval, 2026-12-06, live in Revit: a door noted "NOT EGRESS" was suggested as the exit door because it led outside). A room left with Revit's default name ("Room", "Space", no number) is a name that says nothing, so its Occupancy or Department is read. The door-to-the-outside suggestion cites RCNYS R318.2, the egress door section (R311.1 in the RCNYS is carbon monoxide alarms; R311.1 is only the IRC's number).

Why an allowlist (2026-12-06): reading the word anywhere in a note, less a list of negations, grew that list every review round (isn't, none, TBD, noncompliant, verify, ?, too, below…) and could never be complete. Reading only what is plainly affirmative is complete by construction: whatever else an architect writes, Gordium suggests nothing from it. None of the recorded models carries such a note, so the forms are architects' usual ones (window schedules' EGRESS, EERO).

Not yet: the Revit Ramps category (a reader of its own, with a "these are all the ramps" tick: 17 rows in the audit), and suggesting the building's occupancy group from the rooms' Occupancy (a project question, the check-first topics stack's area).

## Rejected

- **Assume every interior door is "not an exit".** Said in chat first; wrong as a blanket rule (design doc, "Correction to what I said in chat"): a door assumed not an exit skips its own exit-door rules if it really were one. Hence the rule above only for doors between two Rooms neither of which may be outdoors, each proven per rule.
- **A window of a room marked not sleeping, without the basement and attic ticks.** The checker never measures such a window today (it would be moot to the code), but the law still asks basements and habitable attics for one, and Revit can't tell a basement room. Asked.
- **Send `exit: false` / `escape: false` from the add-in.** That is a guessed fact sent as the architect's. The add-in sends what Revit shows (`between_rooms`); the checker applies the law.
- **Ask only about doors "into an exit stair" for the house's exit door.** The house law has no exit stairs; the Building Code's exits are their own mark (Gordium: Exit), already blank-means-not-an-exit.

## What's open

- A window of a room marked not sleeping: the checker sets its blank mark aside only where the house law governs and the house is ticked as having no basements, habitable attics or sleeping lofts (the Building Code's escape check doesn't read those ticks). The Setup checklist always asks it: which code governs is the checker's to decide on facts the form doesn't read (3 or more attached units, more than 3 stories), so the form can't know when the ticks count (review of the final commit, 2026-12-06).
- The Building Code's route exits (Gordium: Exit) were already marked only where they are exits; unchanged.
