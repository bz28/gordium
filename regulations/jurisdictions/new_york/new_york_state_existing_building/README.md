# New York State's Existing Building Code: work on existing buildings

New York's law for the repair, alteration, change of occupancy, addition and relocation of existing buildings: the **2025 Existing Building Code of New York State** (EBCNYS), incorporated by 19 NYCRR Part 1227 and in force since 2025-12-31. A state law folder like its siblings [`new_york_state_building/`](../new_york_state_building/README.md) (the Building Code, for new buildings other than houses) and [`new_york_state/`](../new_york_state/README.md) (the Residential Code): its settings file is `state.yaml`, so it is no place. **No place inherits it yet**, so no check runs it: the plan, [docs/decisions/2026-11-29_ny_existing_building_code.md](../../../../docs/decisions/2026-11-29_ny_existing_building_code.md), brings its egress sections in by parts, and part b decides when a check runs it.

- **Where it applies:** existing buildings the Uniform Code covers, other than the houses Section 1220.2 sends to the Residential Code (Part 1227.2(d)(1)). Not in New York City, which keeps its own construction codes (Executive Law Section 383(1)(c); the plan).
- **The copy:** Public.Resource.Org's on the Internet Archive (`gov.ny.existing.2025`, posted 2026-02-02): ICC's own PDF, real text, not a scan, kept in the code cache outside the repo (copyright: only short exact quotes here), with the same per-copy number, 102102166, as the Building Code's copy. Its fingerprint and the rest: `1_source_documents/sources.yaml`.
- **Brought in (part a, 2026-11-29):** the frame every later part reads: 101.2 to 101.4 (scope and applicability), 301 (the three compliance methods, one chosen by the applicant), 302.1, 302.2, 302.3 and 302.5 (dangerous conditions, the other codes, existing materials, occupancy and use), Chapter 6 (601 to 607: the work area, alteration Levels 1 to 3, change of occupancy, additions, historic buildings), and the Section 202 definitions they use (by the book's italics, 201.1). Cut by `document_extraction/icc_sections.py` (`style: ebcnys_2025`: the Building Code's print, its own footer, its Section 202 titled GENERAL DEFINITIONS).
- **`text_verification.yaml`:** every number of every piece read a second time from the page images by a helper that never saw the extracted text, and each number's comparison read a third way from the whole sentence (`6_coverage_report/` gives the counts).
- **Labels:** every piece a reference (scope, pointers, classifications, definitions) or not for checking (headings, purpose, procedure): part a sets no requirement of a design. **Rules:** none yet; the first come with part b.
- **Not checked yet:** none (`6_coverage_report/gov.ny.existing.2025.rules.yaml`).

## Gordium's readings of two misprinted cross-references

Recorded in the plan with their evidence: 1011.5.5's "Section 804.12" read as 804.14 (Guards), and 804.5.1.1's "Table 804.3.1.1(1)" and "(2)" read as Tables 804.5.1.1(1) and (2). Both are in later parts' sections.

See `regulations/README.md` for what each numbered step means.
