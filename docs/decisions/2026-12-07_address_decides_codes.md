# The address decides the codes (2026-12-07)

**Purpose:** why the project's address, not a hard-coded city, now decides which codes Gordium checks, what happens at an address where Gordium has no zoning rulebook, and why the check runs only the code books chosen in Setup.\
**For:** engineers changing places, the Setup form's codes or the results' code menu; Ben; reviewers of this PR.\
**Kept current by:** the engineer who changes how an address is placed, what a place with no zoning checks, or how a code book choice is sent and shown, in that same PR.

Ben's adjustment 6 of the pane redesign ("the address decides the codes") and Linear GOD-7: "run checks dependent on whatever code book an architect selects", and the results' code list should mean "which code books the architect selected in the set up phase, not the type". Before this, the Revit add-in sent the City of Ithaca for every project. The Buffalo permit models could only be checked by giving them a stand-in Ithaca district (R-3a), which ran Ithaca's zoning on a Buffalo lot. The 26 zoning lines of 365 Connecticut St included one "does not comply" (lot coverage) that was never Buffalo's law.

## Decisions

1. **The address picks the place** (`rule_format.place.place_for_address`). A place Gordium has a zoning rulebook for (the City of Ithaca) wins when the words after the street name it, or its ZIP code does, and no neighbour or nearby town sharing its mail is named (Lansing, the Town of Ithaca). Otherwise the address's state, from its state words or its ZIP code, gives the **state-wide place**: `regulations/jurisdictions/new_york/new_york_statewide/statewide.yaml`. Anything else is a plain error asking for the town and state; no place is ever guessed. A street named for a place ("10 Ithaca St, Buffalo") or a house number that looks like a ZIP code never decides it.
2. **New York City is refused.** Executive Law §383 (nysenate.gov, read 2026-12-07) keeps a city of more than one million people under its own codes, so the State's Uniform Code doesn't govern there. Its boroughs' names and ZIP codes are refused in those words. The rest of ZIP 110 is Nassau County, which is under the Uniform Code, so it is not refused.
3. **A state-wide place checks the state law alone, with no district.** It inherits New York's three books (Residential, Building, Existing Building) and has no zoning code. Its settings name the place whose use words it reads (`use_words_from`), only so the Setup form's Use choices and R101.2's reading of dwellings work there. It is never in `places()`, so the Rhino plugin's single place stays Ithaca. The check (`check._check_state_law`) needs no zone and runs the egress laws as before. Zoning is one item, "Local zoning: not checked", with the settings' own words. It is counted as not checked, so the design is **never said to comply** (principle 4), and there is no needs-review row per zoning rule. The Excel workbook writes no zoning worksheet there.
4. **The check runs the code books chosen in Setup.** The lot fact `code_books` lists the keys (`zoning`, or a state law's `<state>/<name>`), and the Codes list (`codes_in_force`) gives each book its key. With nothing chosen, every book in force runs, as before. A book left out never runs: it gets one "not checked" line and section, its name in the summary, and the design is never said to comply. An empty list, an unknown key, or zoning where the place has none is refused in words.
5. **The results name the books.** The answer's `view.code_books` lists every book in force with its title, whether it was chosen and whether it ran. The add-in's code menu ("All codes") lists the books that ran, by name, instead of phases and topics. A book picked shows its own lines, and a fail in another book is still shown. An older worker's answer keeps the old menu.
6. **The add-in asks the worker for the address's place** (options with `"address"`). The answer's `place` says which place it is, whether Gordium has its zoning, and why. The Setup form asks for the district only where the place has zoning, the facts carry the place's jurisdiction and the address, and the Codes tab names the place and says plainly that local zoning isn't checked. A blank address keeps the City of Ithaca (the four-unit test model has none), and the Codes tab says so and asks for the address.
7. **`zone_stand_in` is gone.** Nothing reads it any more: the Revit add-in never sent it, and the workbook now reads the zoning section's state. The recorded Setup facts in `test_data/permit_models/*/setup_facts.yaml` keep their stand-ins as a record of what was run then.

## How we know

- `packages/rule_format/tests/test_statewide_place.py`: each address case above, expected from the law and USPS ZIP ranges, never from Gordium's output.
- `packages/design_checker/tests/test_address_decides_codes.py`, on the real Buffalo permit models:
  - Every egress line of the stand-in check is the same line, word for word, in the address's check: 2,159 lines for 288 Linwood Ave and 1,279 for 365 Connecticut St.
  - Zoning becomes one "not checked" line, and "Ithaca" appears nowhere in the answer.
  - A book left out never runs and is named; the refusals are pinned.
- Each pin was checked to fail with its fix reverted (PR description).

## Open

- **A blank address checks as the City of Ithaca.** This keeps the four-unit test model working. Whether a blank address should block the check instead is Ben's call.
- **A Codes-tab tick per book** (sending `code_books` from Setup) waits on the Setup redesign (#454). The worker already honours the fact.
- **The City of Ithaca's ZIP codes are shared** with the Town of Ithaca and others. An address that gives only "Ithaca, NY 14850" is placed in the City, and the Setup form's lookup checks the lot against the City's map, as before.
