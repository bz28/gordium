# How Gordium keeps its rules trustworthy

**Purpose:** the promises Gordium makes about its rules, and the check and test that enforce each one.\
**For:** architects, shareholders and new engineers; no coding knowledge needed.\
**Kept current by:** the engineer who adds or changes a rule check (`packages/rule_format`), in that same PR.

## The idea in one minute

Gordium makes **promises** to architects (the core principles in `CLAUDE.md`). For each promise, the software runs a **check** on every rule, so a rule that would break the promise is rejected before anyone can use it. For each check, there is a **test** that proves the check works.

```
Promise to architects   →   Check on every rule   →   Test that proves the check works
```

Like a building department: the code (promise) says exits must be marked; the plan examiner (check) rejects drawings without exit signs; a training exam (test) proves the examiner catches the missing signs.

The software that runs the checks is called the **inspector** (`python -m rule_format`). It runs automatically on every change to the project.

## What a rule looks like

Every rule is written the same way. Here is R-1b's rear yard, with what each line means:

| Line | Example | Meaning |
|---|---|---|
| `title` | Rear yard minimum (chart p.3, note 16) | A short label so you can tell rules apart. There's no retelling of the law: you read the city's own words in `sources`, and `examples` show what the rule does |
| `check` | `rear_yard >= max(min(0.25 * lot_depth, 50), 20)` | The same rule as a yes/no question the computer can answer |
| `applies_when` | `use == "one_family_detached"` | Which buildings it applies to (optional) |
| `review_when` | lot depth unclear on an irregular lot | When the computer must hand it to an architect instead of deciding |
| `sources` | zoning charts, page 3, lines 42–43, "Rear (minimum, % of depth or feet, 25%/ …" (the exact row) | Exactly where in the city's documents it comes from, down to the line |
| `examples` | rear yard 25 ft, lot 90 ft deep → **pass** | Worked examples, like the ones in a code commentary |
| `status`, `approved_by`, `approved_on`, `approved_hash` | draft · (architect) · (date) · (fingerprint) | Who approved it, when, and a fingerprint of the rule as approved (so any later edit shows) |

## The promises and their checks

| Promise to architects | Why it matters | So the inspector rejects a rule that… | Example test |
|---|---|---|---|
| **Every rule shows where it came from** | You can always ask "says who?" and get the page and the words | has no source · cites a document we don't hold · cites a document that has changed since we recorded it · doesn't say exactly where on the page its quote is (page and line numbers) · quotes words that aren't exactly on those lines · quotes "5 feet" where the page says "25 feet" | A rule quoting "30%" where page 3 says "25%" → rejected |
| **Approval, when it's switched on, can't be faked or go stale** (approval is deferred for now, decided 2026-10-19: rules stay drafts and are used once every other check passes) | AI can draft, but only a licensed person approves | is marked approved by someone not on the architects list (`regulations/reviewers.yaml`) · is approved by the person who drafted it · still has open questions for the architects · has no approval date · was **changed or moved to another district after it was approved**, or **a document it cites was replaced by a new version** (its fingerprint no longer matches, so it needs approving again) | A rule "approved by claude" → rejected |
| **Checking never uses AI; same design = same answer** | Results are predictable and repeatable, like a calculator | uses anything other than plain math in its formula | A formula that tries to run a program → rejected |
| **Never a false pass** | A wrong "pass" could put an illegal building on paper; a "needs review" only costs a second look | has a formula that isn't a clear yes/no question · has worked examples that don't come out as stated · doesn't have at least one example that passes and one that fails (so the formula is really tried both ways) | "rear yard minus 20" (a number, not a yes/no) → rejected |
| **Rules are consistent** | Every rule reads the same way; a typo can't silently break one | uses a measurement, use or topic name that isn't on the official lists · has missing or unknown fields · repeats an id or a line | "rear_yrd" instead of "rear_yard" → rejected |

## How a design gets its result

For each rule, in this order:

1. Doesn't apply to this building → **not applicable**
2. What it requires is a fact the architect states, and they state it (a manual fire alarm system throughout, every exit stairway a smokeproof enclosure) → **met (as you stated)**: never a pass, because Gordium didn't verify it; it quotes the statement and is counted apart from what complies ([decision](decisions/2026-11-30_met_as_stated.md))
3. Something only an architect can judge → **needs review**
4. A reason for caution (e.g. irregular lot) → **needs review**
5. Otherwise the yes/no question → **pass** or **fail**; a pass that rests only on what the architect states (a sprinkler system stated throughout, a standpipe class) reads **met (as you stated)**, because "complies" means Gordium checked it from the model

If a measurement is missing or unusable (no value, not a real number, negative, text where a number belongs, a use name the city doesn't have), it is treated as unknown: the answer is **pass** or **fail** only if it would be the same whatever that measurement turns out to be (a 30 ft house complies with "at most 35 ft, or more with larger yards" whatever its yards are); otherwise → **needs review**. If the math can't be done (like dividing by zero, or comparing a number with text) → **needs review**. A rule file whose formula couldn't make sense for any value (a number compared with text) is refused when the rules are checked, before it is ever used.

**Zoning and egress are two results of one check.** A City of Ithaca check also runs New York State's house-code egress rules (escape windows, stairs, handrails, guards, the exit door, sleeping lofts), each on every bedroom, window and stair drawn. Handrails, guards and sleeping lofts aren't read from the drawing yet, so their rules say needs review ("not read yet"), never a pass. The result shows each law with its own status: zoning can say it complies while egress says **waiting: no rooms drawn yet** (during massing, before the interior is drawn). Waiting is never a pass: the design as a whole doesn't read as complying until egress has been checked. In that case the headline reads "Zoning complies · Egress waiting: no rooms drawn yet" in a calm grey, not amber and with no "?" (Ben, 2026-11-15), while the status underneath stays needs review. Each egress result names the part ("Bedroom 1 › Window 1"), the code section and its words, and for a fail what has to change ("sill height 48 in, needs ≤ 44 in"). How: [rules for each part](decisions/2026-11-12_rules_for_each_part.md), item 12.

**How the results are grouped for reading** (the panel and the permit sheets alike): what does not comply first, one line per part with every failing rule; then what needs review that the architect can act on (a judgment, a value the drawing can give, or a check that already fails on what was measured: "may not comply"); then, one line per cause, what needs review only because Gordium can't read it yet ("Not read from the model yet: handrails (10 rules), guards (7 rules)…: review these"); then what complies, folded. The headline counts what an architect counts: "Egress: 1 does not comply · 2 to review · 9 comply · 13 parts not read yet · 86 sections not checked yet". Grouping is presentation only: every result keeps its status, every rule is listed under its line, and the design's state is decided exactly as above. Why and how: [results grouping](decisions/2026-11-16_results_grouping.md).

## How we know the checks themselves work

| Method | What it shows | Status |
|---|---|---|
| **Tests**: mostly "take a good rule, break one thing, confirm it is rejected", plus "confirm good rules pass" | The checks do their job | All passing; GitHub re-runs them before every merge, the full suite on every pull request before it is marked ready (counts are in each PR) |
| **Repeated independent review**: a fresh reviewer who didn't write the code looks for holes, skeptics try to disprove each one (two for anything that could give a false pass, one for wording), survivors get fixed, and it repeats until a round finds nothing | Catches what the author didn't think of, including problems the fixes themselves created | Recorded per round in the PR |
| **Breaking each fix on purpose** ("pins"): undo a fix and confirm a test notices | No fix is unguarded | Every fix pinned; recorded per review round in the PR |
| **Planted mistakes in real rules**: wrong numbers, wrong pages, invented quotes in copies of the real R-1b | How many real-world mistakes get caught | Planned with R-1b |
| **The architects' own mistakes** from their worked example | Real errors from practice are caught | Planned with R-1b |
| **Every escape becomes a check**: any bad rule found later gets a new check and test | The inspector improves over time | Ongoing |

## What the inspector can't do

It can tell whether a rule is **well-formed and traceable**, not whether it **reads the law correctly**. That is confirmed separately:

1. **The quote is real and in the right place**: checked automatically against the exact lines of the document's extracted text. The extracted text is re-made from the PDF on every change (`python -m document_extraction --check` in CI) and must match exactly, so it can't be edited by hand. A cited chart line pins the row; the right *column* (district) is confirmed by step 2 (architect review is deferred for now).
2. **Two independent versions agree**: R-1b drafted by Claude from reading (an answer key once architects approve it) must match the chart reader's R-1B cells, read by code from the table the PDF draws (`test_r1b_matches_chart.py`): each rule passes exactly at the chart's value and fails just past it, every numbered R-1B cell is cited by a rule, and the use list matches the chart's marks. It also agrees with the architects' own spreadsheet check (`test_answer_keys.py`).
3. **An architect approves it** (deferred for now: until approval is switched on, people read and check the rules through the generated rules spreadsheet, with links to the city's exact words).
4. **Real city decisions** (planned): run the rules on real Ithaca projects the city has already ruled on (permits, zoning board decisions). A mismatch means a rule or an exception is wrong.

## What approval records can and can't prove (today)

The approval lines say *who* approved and *when*, and the fingerprint shows whether the rule changed afterwards. They do **not** prove the named architect really clicked "approve": anyone who can edit the files could type those lines and compute the fingerprint. Until approvals come through the architects' own accounts (GitHub approvals or the planned review app), approvals are trusted only because every change is reviewed in a pull request: the review loop, then a merge by the cloud orchestrator for a pull request with no live Revit checks, or by the Windows orchestrator after its live Revit eval for one with them (CLAUDE.md, Git workflow, Ben 2026-12-22). A change to an approval line needs Ben's own review.

## Choices for the architects to confirm

These are engineering judgment calls, not facts from the code:

- A source cites the exact lines its quote sits on, and the quote must match those lines as whole words and numbers ("tokens"): "5 feet" never matches inside "2.5 feet" or "25 feet", "R-1" never inside "R-1b". One quote is one unbroken passage.
- Lengths are always in feet, areas in square feet.
- The list of measurements rules may use (`packages/rule_format/rule_format/measures.yaml`).
- The list of topics (`regulations/document_extraction_guide/vocabulary.yaml`).
- The order results are decided in (above).
