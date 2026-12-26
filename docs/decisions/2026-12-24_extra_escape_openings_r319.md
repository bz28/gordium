# Extra escape openings in one room: do they all have to meet R319.2 to R319.4? (2026-12-24)

**Purpose:** what the law says, and what Gordium's reading is, on whether a sleeping room's second (or third) escape opening must meet the size, sill and area-well rules when another opening in the room already meets them.\
**For:** engineers changing the house escape-opening rules (`general.r319_*` in `regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml`) or the Building Code's (`general.bc_1031_*`); Ben.\
**Kept current by:** whoever changes those rules, or records an answer from the architects or the City, in that same PR.

Found while building GOD-217 (Linear). It was researched under CLAUDE.md's "Resolve before asking" on 2026-12-24 and
nothing was changed in the rules. Today the R319 rules hold every opening marked as an escape opening to every limit,
while the Building Code's 1031 rules give an extra opening "needs review" where another opening in its room complies.

## What the law says

- **Escape doors (R319.3): answered by the law.** "Where a door is provided as the required emergency escape and
  rescue opening, it shall be a side-hinged door or a sliding door" (RCNYS 2025, R319.3, PDF p.103). It is about the
  door serving as the required opening only. BCNYS 1031.4 reads the same.
- **Size, sill and area wells (R319.2, R319.4): Gordium's reading, to confirm (strong common practice, no written
  authority found).**
  - R319.1 asks each room for a count: "every sleeping room shall have not less than one operable emergency escape
    and rescue opening" (PDF p.102).
  - R319.2 says only "Emergency escape and rescue openings shall have minimum dimensions …" and R319.4 "An
    emergency escape and rescue opening where the bottom of the clear opening is below the adjacent grade shall be
    provided with an area well", with no "required" and no "where provided" (PDF p.102 to 103).
  - R202 defines such an opening by what it does: one "that provides for a means of escape and access for rescue in
    the event of an emergency" (PDF p.40).
  - The 2012 IRC said "**All** emergency escape and rescue openings shall have a minimum net clear opening of 5.7
    square feet" (R310.1.1). Later editions dropped "All".
  - The 2021 IRC rewording of the sill rule (ICC proposal BCAC IRC 3-2 / IBC 10-4) was stated as coordination of the
    IBC and IRC only.

  The reading: a room needs one opening that meets every limit, and further openings the architect marks need not.
  The literal counter-reading is that R319.2 and R319.4 omit the "required" that R319.1.1 and R319.3 use, so they
  cover every escape opening. No source found adopts it.
- **Not found:** no NY Department of State code interpretation on this (dos.ny.gov, searched 2026-12-24), and no
  quotable ICC commentary (it is paywalled). Secondary sources frame the rule per room, "at least one", without saying
  either way. Examples: Fine Homebuilding, 2019-02-27, finehomebuilding.com/2019/02/27/emergency-escape-and-rescue-openings;
  Minnesota DLI fact sheet, dli.mn.gov/sites/default/files/pdf/fs-emergency-escapes.pdf. Both accessed 2026-12-24.

## What Gordium does with it

- **The rules don't change yet.** The R319 rules keep holding every marked opening, which is cautious: it can only
  give a wrong fail, never a false pass.
- **The escape openings a Revit model may leave out (GOD-217) rest on this reading.** An opening on a closed workset
  or in an unloaded link isn't sent. Under this reading it matters only in a room sent no escape opening at all
  (that room's required opening may be the hidden one), so only such a room gets a stand-in, a review on every R319
  (and BF103.2) rule held by each opening, unless the house's claims of none make it not apply
  (design_checker.egress._house_openings_left_out); R319.1's count of one per room and R319.6 give it no row. A
  room sent one needs none. Under the literal reading a hidden extra could still matter, so the scoping is itself
  this reading, and its words say so.
- **When the reading is adopted**, it is the Building Code's shape: an undersized extra opening in a room where
  another opening fully complies is "needs review" with this note, never a pass, and a room with no fully compliant
  opening fails R319.1. It is shown to the architect as a reading to confirm.
- An answer from the architects or the City (who, when, which project) replaces this reading.
- Tracked in Linear under GOD-217.
