# Research: does a courtyard's ground count in the grade plane?

**Purpose:** the research behind `grade_plane#3`, Gordium's open question on whether the walls of a courtyard enclosed by the building are "sides of the building" for Ithaca's grade plane. It follows CLAUDE.md's "Resolve before asking" ladder (the law, then official interpretations, then commentary, then other places) and classifies the question.\
**For:** architects answering the question; anyone checking why Gordium holds a building with a courtyard at needs review; the engineer who changes `model_measurement/places/ithaca_city/measure.py` (`_courtyards`, `_courtyard_held`).\
**Kept current by:** nobody: a dated record. New research gets its own dated report. An answer goes into `definitions.yaml` (grade_plane) and `docs/questions_for_architects.md` §4.2.

**Class** (as in `2026-10-20_architect_questions.md`): **C**, genuinely unclear, an open question.

## The question

A courtyard here is open to the sky and walled on every side by the building. Seen from above, it is a hole in the building's outline. Are its walls "sides of the building at exterior walls", so that the ground in the courtyard counts in the grade plane? A courtyard open on one side (a U shape) isn't asked about: its walls are part of the building's outline.

### 1 What was searched

1. **The law** (rank 1). Ithaca's zoning code, chapter 325, read for every section that uses the grade plane: §325-3B GRADE PLANE, HEIGHT OF BUILDING and STORY (p.11 and on), and §325-45.2B.
   - The definition reads: "GRADE PLANE — A reference plane representing the average of finished ground level on each side of the building at exterior walls." (p.11, lines 32 to 33)
   - It adds: "On the sides of the building where grade is level, the measurement will be taken at a point adjoining the building. Where the finished ground level slopes away from the exterior walls, the measurement shall be taken at the lowest point within the area between the building and the lot line or, where the lot line is more than six feet from the building, between the building and a point six feet from the building." (lines 33 to 37)
   - No section mentions courtyards or courts in measuring height or grade.
2. **Official interpretations** (rank 2). No City of Ithaca record or Board of Zoning Appeals decision on the grade plane at a courtyard was found.
3. **Commentary** (rank 3). Ithaca's definition follows the model building code's (IBC §202).
   - The ICC's *2012 IBC Handbook* says "The method for calculating grade plane can vary based on the site conditions" (https://media.iccsafe.org/news/eNews/2014v11n20/2012_ibc_handbook_p32-34.pdf).
   - Its worked example (Figure 202-12) averages the grades at the four outside corners and says nothing of courtyards.
4. **Other places** (rank 4).
   - Des Moines WA's single-family height worksheet averages the midpoints of the four exterior walls (https://www.desmoineswa.gov/UserFiles/Servers/Server_17385004/File/Departments/Planning%20and%20Building/Development%20Services/Permit%20Applications%20&%20Worksheets/Height%20Calculations%20for%20SFR_201406101030326591.pdf).
   - Kirkland WA's average building elevation handout weights the outside walls by length (https://kirklandwa.gov/files/sharedassets/public/v/3/planning-amp-building/planning-applications-and-forms/average-building-elevation-handout.pdf).
   - Neither mentions a courtyard. Chicago's building code leaves courts out of building area, which is a separate measurement from height (https://codelibrary.amlegal.com/codes/chicago/latest/chicago_il/0-0-0-2662589; all searched 2026-12-26).

### 2 Why it is still open

A courtyard's walls are exterior walls: they face the outdoors. That favours counting them. But "each side of the building" may mean only the building's outside sides, and every worked method found averages those alone. Nothing settles it, so it goes to the architects (`docs/questions_for_architects.md` §4.2, `[grade_plane#3]`).

### 3 What Gordium does until it is answered

From a model, Gordium leaves a courtyard's ground out only where that is the strict side. That means each courtyard wall has a spot grade within 2 ft, and no spot in the courtyard is below the grade plane the outside walls give. Counting the courtyard could then only raise the grade plane, and a higher grade plane gives a lower height and a basement less likely to count as a story.

Otherwise, height and stories get needs review (GOD-269). Flat ground is flat everywhere, so a building on flat ground is never held for a courtyard.
