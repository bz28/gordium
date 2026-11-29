# Cross-law citation: a law's rules quoting another law's book (2026-11-29)

**Purpose:** how a state law's rules may quote another state law folder's book (New York's Existing Building Code quoting the Building Code's 1020.5), what is checked, and how the frozen certificate keeps track of the other law.\
**For:** engineers drafting rules that point into another code; reviewers of the PR.\
**Kept current by:** whoever changes `rule_format`'s source checks, `state.yaml`'s `cites` or the certificate's inputs, in that same branch.

The Existing Building Code often sends its reader to the Building Code: 804.8 allows dead ends "in accordance with" the Building Code's 1020.5, and when a story needs two exits is the Building Code's 1006.3.4. Until now a rule could quote only its own law's books, so those rules stayed flags (part c3, [the EBC plan](2026-11-29_ny_existing_building_code.md)). Copying the Building Code's book into the EBC folder would mean two copies of the same text and second reading, which could drift apart. So a law now names the laws it may quote, and its rules quote them where they already are.

## Decisions

1. **A law names what it cites.** A state law's `state.yaml` may say `cites: [<state>/<name>, ...]`: other state law folders (each has a `state.yaml`), each named once. A law can't cite itself, and no chain of cites may come back to it (`state_law.cites_problems`). The EBC cites `new_york/new_york_state_building`.
2. **A quote names its law.** A rule source quoting a cited book says so: `{law: new_york/new_york_state_building, file: gov.ny.building.2025.pdf, page, lines, quote}`. A cited file without `law`, a `law` the state.yaml doesn't cite, a `law` on the law's own book, and a file that isn't in that law's `sources.yaml` are all problems. A file name two laws share is a problem in both (a quote must point at one book). A cited chart cell can't be quoted; its lines can.
3. **The same checks, against the cited law's files.** The quote is checked word for word against the cited law's text (from the code cache, as its own law's quotes are; skipped and listed where the cache isn't there, never passed). It must sit wholly in one piece the cited law brought in and read a second time (its `text_verification.yaml`); this is checked from the repo's files, with or without the cache. Its numbers come from that second reading (`code_numbers`), exactly as for the cited law's own rules. Pieces, labels and coverage stay the cited law's: the citing law labels only its own book.
4. **Frozen with the cited law.** A citing law's certificate (`rule_format/published.py`) records every file of each cited law's folder as an input, the way it records its own: its `sources.yaml`, text, pieces, labels, second reading, `state.yaml` and every rule file, the Building Code's chapter files included (not only `general.yaml`, and not only what the compile happened to open). Every folder of the cited law is listed too, so a file appearing there counts. An edit to any of them makes the citing law's certificate stale, and the check gives no rules until it is published again. A cited PDF's fingerprint is part of what an approval covers.
5. **Shown with its own book.** The panel names a cited section with its book's short name first ("BCNYS 1020.5", from the cited document's title), and gives the cited document's title and address, so an architect never reads a Building Code section as an EBC one. The law's `documents` (what the panel shows) carry each cited document, marked `cited_from`.

## Alternatives rejected

- **Copy the cited pieces into the citing folder.** Two copies of the same text and second reading, which can drift apart; and a copy is a second place to keep the copyright limits.
- **Let any rule quote any law in the repo.** A rule could then lean on a book its law never adopts. Naming `cites` makes each pairing a reviewed decision, and limits what the certificate has to track.
- **Freeze only what the compile opens.** The audit hook already records those, but a cited rule file the compile doesn't open today could matter tomorrow. The whole folder is cheaper to reason about.

## How we know

`packages/rule_format/tests/test_cross_law_citation.py`: made-up laws for each rule of the check (a good quote, each wrong `law`, a quote outside a piece read twice, with and without the cache, a shared file name, every kind of bad `cites`, a cycle), and the real EBC quoting 1020.5's 20 feet (allowed) and 25 feet (refused). `packages/rule_format/tests/test_published.py`: the EBC's certificate lists every file and folder of the Building Code, and an edit to a chapter file, the rulebook's index, the labels, the second reading, the pieces, `sources.yaml` or `state.yaml`, or a new file, makes it stale. With the folder inputs taken out, the chapter file, index, labels and new-file cases fail. `packages/design_checker/tests/test_panel_data.py`: "BCNYS 1020.5" and the Building Code's title and address on the EBC's quote.
