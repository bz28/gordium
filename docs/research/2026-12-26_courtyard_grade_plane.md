# Research: does a courtyard's ground count in the grade plane? (City of Ithaca, §325-3B GRADE PLANE)

**Purpose:** the research behind `grade_plane#3`, Gordium's open question on whether the walls of a courtyard enclosed by the building are "sides of the building" for Ithaca's grade plane. It follows CLAUDE.md's "Resolve before asking" ladder (the law, then official interpretations, then commentary, then other places) and classifies the question.\
**For:** architects answering the question; anyone checking why Gordium holds a building with a courtyard at needs review; the engineer who changes `model_measurement/places/ithaca_city/measure.py` (`_courtyards`, `_courtyard_held`).\
**Kept current by:** nobody: a dated record. New research gets its own dated report. An answer goes into `definitions.yaml` (grade_plane) and `docs/questions_for_architects.md` §4.2.

Chapter 325 quotes are from Gordium's stored copy
(`regulations/jurisdictions/new_york/ithaca_city/2_extracted_text/chapter_325_zoning_2026-10.jsonl`); page numbers
are that PDF's pages. Web sources were read on 2026-12-26.

**Class** (as in `2026-10-20_architect_questions.md`): **A** = answered by the code's own text; **B** = Gordium's
reading, well sourced, shown to the architect to confirm; **C** = genuinely unclear, an open question.

The question: a courtyard here is open to the sky and walled on every side by the building, so seen from above it is
a hole in the building's outline. Are its walls "sides of the building at exterior walls", so that the ground in it
counts in the grade plane? A courtyard open on one side (a U shape) isn't asked about: its walls are part of the
building's outline.

## 1. What was searched

- **The law (rank 1):** §325-3B GRADE PLANE, HEIGHT OF BUILDING and STORY, and §325-45.2B, read for every use of the
  grade plane. The definition (p.11, lines 32 to 37): "GRADE PLANE — A reference plane representing the average of
  finished ground level on each side of the building at exterior walls. On the sides of the building where grade is
  level, the measurement will be taken at a point adjoining the building. Where the finished ground level slopes
  away from the exterior walls, the measurement shall be taken at the lowest point within the area between the
  building and the lot line or, where the lot line is more than six feet from the building, between the building and
  a point six feet from the building." No height or grade section of chapter 325 mentions a court or courtyard.
- **Official interpretations (rank 2):** no City of Ithaca record or Board of Zoning Appeals decision on the grade
  plane at a courtyard was found.
- **Commentary (rank 3):** the ICC's *2012 IBC Handbook* on the model code's GRADE PLANE
  (https://media.iccsafe.org/news/eNews/2014v11n20/2012_ibc_handbook_p32-34.pdf). The model code's words differ
  from Ithaca's at the very phrase in question: "a reference plane representing the average of the finished ground
  level adjoining the building at its exterior walls" (the handbook, giving the IBC's definition), against Ithaca's "on each side of the building at
  exterior walls". The handbook: "The method for calculating grade plane can vary based on the site conditions. Where
  the slope is generally consistent as it passes across the building site, it may only require the averaging of a
  few points along the exterior wall of a rectangular-shaped building, as illustrated in Figure 202-12. Where the
  slope is inconsistent or retaining walls are utilized, or where the building footprint is complex, the
  determination of grade plane can be more complicated. In such cases, a more exacting method for calculating the
  grade plane must be utilized." It names no courtyard.
- **Other places (rank 4):**
  - Des Moines WA's single-family height worksheet averages the midpoints of the four exterior walls
    (https://www.desmoineswa.gov/UserFiles/Servers/Server_17385004/File/Departments/Planning%20and%20Building/Development%20Services/Permit%20Applications%20&%20Worksheets/Height%20Calculations%20for%20SFR_201406101030326591.pdf).
  - Kirkland WA's average building elevation handout weights the outside walls by their length
    (https://kirklandwa.gov/files/sharedassets/public/v/3/planning-amp-building/planning-applications-and-forms/average-building-elevation-handout.pdf).
  - Chicago's building code leaves courts out of building area, which is a separate measurement from height
    (https://codelibrary.amlegal.com/codes/chicago/latest/chicago_il/0-0-0-2662589).
  - None of them says how a courtyard counts toward the grade plane.

## 2. Open question: do a courtyard's walls count? — C

A courtyard's walls are exterior walls, because they face the outdoors. The model code's "at its exterior walls" would
count them, and its handbook asks for "a more exacting method" where "the building footprint is complex". But
Ithaca's definition reads "on each side of the building", which may mean only the building's outside sides, and every
worked method found averages those alone. Nothing settles it, so it goes to the architects
(`docs/questions_for_architects.md` §4.2, `[grade_plane#3]`). The options are (a) the walls count, so the courtyard's
ground counts; or (b) only the outside walls count.

## 3. What Gordium does until it is answered

From a model, Gordium leaves a courtyard's ground out only where that is the strict side. Every courtyard wall must
have a spot grade within 2 ft (one at a wall's foot under an eave counts), and no spot in the courtyard may be below
the grade plane the outside walls give. Counting the courtyard could then only raise the grade plane. A higher grade
plane gives a lower height, and makes a basement less likely to count as a story.

Otherwise, height and stories get needs review (GOD-269). Flat ground is flat everywhere, so a building on flat
ground is never held for a courtyard.
