# excel_export

**Export to Excel** (Linear GOD-5): the tabs an architect can submit, put in front of the check's report workbook
(the one `design_checker.check` writes when a check is given a report path: its Check, Inputs and Output tabs
follow). The workbook opens on the first tab. Plain code over the check's own answer (its view): nothing is decided
here, and nothing is ever kinder than the check.

| Tab | What it is |
|---|---|
| **Zoning worksheet** | Only where the check ran the place's zoning: a check whose zoning wasn't checked (no zoning rulebook for the address's place, or zoning left out in Setup) or with no zoning section gets none, and Codes summary says why (`zoning_left_out`). The City of Ithaca's Board of Zoning Appeals worksheet ([the form, as received](../../regulations/jurisdictions/new_york/ithaca_city/forms/)), filled in from the check: the same header, column numbers 2 to 16 and titles, and row labels, word for word |
| **Codes summary** | Which New York code governs and why, each code's summary line (each code named by its book's title, as the pane's code menu names it), and the check's general lines about each code (the existing-building question, what the interior drawing doesn't say) |
| **BCNYS Ch 10**, **RCNYS Ch 3**, … | One tab per chapter of each code checked (Building, Residential), one row per clause. A line no chapter places (the Existing Building Code's, until its contents list is in Gordium) is on Codes summary, never left out |

## The zoning worksheet

| Row | What Gordium writes |
|---|---|
| Header | **Address** and **Use District** from the check; the Appeal Number keeps the form's "BZA-"; Date, Applicant, Owner and Application Type are left blank |
| District Regulation for Proposed | The District Regulations Chart's own cell for the district, as the rules Gordium ran quote it ("Multiple family dwelling, new construction: 6,000 sf [fn7]"), the footnote's words when the rule quotes it, and "This lot: ≥ 30'-0\"" when the check settled the column on one limit |
| Proposed Condition and/or Use | The measured value, as the panel shows it. A value that needs review is **never written as a number**: "Needs review: \<why\>" |
| Note Non-Conforming Conditions for Proposal | **"Non-conforming" only for a measured fail** (with the value and the limit). "Needs review", "Not checked yet", "Met as you stated" or "Not applicable" in words; "Conforms as noted (see Proposed): confirm" when the pass rests on a reading of the law or an assumption (the Proposed cell gives it, as the pane does); **blank only when Gordium measured it and it conforms, with nothing to note**. A column Gordium has no rule for: "Not checked by Gordium: check by hand" |
| The first three rows | The existing condition, on Gordium's reading of the form (both blocks are labelled "Proposed"; only the second's last row says "for Proposal": a reading to confirm). Gordium doesn't measure the existing building for zoning, so they are left for the architect; their District Regulation row has the chart's words, as on the City's form, without Gordium's limit for this lot (that is the proposal's) |

Which rules fill which column: `worksheet.COLUMNS` (by the part of the rule id after the district). The side yards
are one rule with two lines: the wider side is the form's **Side Yard** (the chart's "one side minimum", the larger
number in every district), the narrower its **Other Side Yard**. Every zoning line of the check that is no column of
the form (the stream setback, the eaves, the "not checked yet" lines) is listed under the form, so a non-conforming
condition can't be left off the sheet. The City's form also has a district form-based table (MU-1's); it is not
written, since no district Gordium has rules for is a form district yet.

## The code tabs

| Column | What it holds |
|---|---|
| Clause | The clause's number and heading, as the code's contents list cuts it ("1006.2.1 Egress based on …"), in number order |
| Required | Each rule Gordium ran on it, in Gordium's words, with its limit where one was worked out |
| Proposed | Each part's measured value where the check settled it (fails first, 12 at most, then "and N more"); lines not settled are counted, never given a number |
| Non-conforming? | **"Yes"** only for a measured fail (each failing part named); "Needs review: \<short reason\>"; **"No"** only when every line complies ("No, as noted (confirm)" with what a pass rests on, as the pane says it); "Met as you stated", "Not applicable" |
| Notes | The code's own words (each rule's first quote) and where they are |

Under each chapter: its sections and pieces Gordium doesn't check yet, so a chapter never reads as complete. The
whole line of every part, with its whole reason, stays on the Check tab.

## Samples

```
python -m excel_export samples <folder>
```

Writes the workbook of the four-unit apartment (the Revit add-in's own request for it) and of two hand-worked zoning
scenarios with one measured non-conforming condition each (an R-1b rear yard 6 in. short; a B-1b office under the
25 ft minimum height). CI keeps them as a build artifact.

## The code

| File | Job |
|---|---|
| `worksheet.py` | The zoning worksheet: its content as plain data (`worksheet`), then the tab (`write`) |
| `code_tabs.py` | The code tabs: their content (`code_tabs`, `clause_row`), then the tabs (`write`) |
| `__init__.py` | `add_to(wb, view, facts, rule_ids, not_applicable, which_code)`: both, in front of the report's tabs |
| `topics.py` | What the workbook calls a code book's lines, as the Revit pane does: each state-law row of the Check tab by its topic (its check set's name: "Alarms, standpipes and smoke control · Needs review", never "Egress · Needs review"), a line of no topic and each book on Codes summary by the book's own title ("2025 Building Code of New York State (BCNYS)"). Words only: a row's result is the check's own |
| `__main__.py` | The samples |

After pulling this package into an existing checkout, run `pip install -e ".[dev]"` again: an editable install
made before it doesn't know the package (the Revit and Rhino workers set their own path to every package, so only a
developer's own shell is affected).

A second place needs its own form: the worksheet's columns are the City of Ithaca's chart's (§325-8A).
