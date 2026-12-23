# A door's capacity for the occupants it serves (GOD-107, 2026-12-21)

**Purpose:** how Gordium checks BCNYS 1005.3.2 ("Other egress components") for doors, and why a door passes or needs review (it is never failed).\
**For:** engineers changing the rule `general.bc_1005_3_2_other_components`, `design_checker/occupant_load.py` or the door readings; reviewers; the architects, for what a result means.\
**Kept current by:** the PR that changes the rule, the door's occupant load, or the facts the 0.15 in factor rests on.

**The law.** 1005.3.2: "The capacity, in inches, of means of egress components other than stairways shall be
calculated by multiplying the occupant load served by such component by a means of egress capacity factor of 0.2 inch
(5.1 mm) per occupant." Exception 1 lowers the factor to 0.15 inch "For other than Group H and I-2 occupancies ... in
buildings equipped throughout with an automatic sprinkler system installed in accordance with Section 903.3.1.1 or
903.3.1.2 and an emergency voice/alarm communication system in accordance with Section 907.5.2.2". Exceptions 2 and
3 give assembly seating its own factors. 1010.1.1 asks the same of each door ("The required capacity of each door
opening shall be sufficient for the occupant load thereof").

**What Gordium does.** One row per door the model gives:

- **Width:** the door's stated clear width, the measure 1010.1.1's size rule reads (the maker's clear opening: for a
  pair it may be one leaf's or both leaves' together).
- **Occupants served:** the door's occupant load as Gordium already works it out for 1010.1.2.1, from the routes and
  the rooms' loads: two readings, the **least** it must serve and the **most** it may serve. A door another story's
  occupants may pass (an exit stair's foot, its discharge) carries the largest story above or below that may come
  (docs/decisions/2026-12-17_door_load_other_stories.md), whose load may be its proven ceiling (area / 5,
  docs/decisions/2026-11-26_occupant_load_upper_bound.md, on that decision's three stated facts only). A room on the
  door's own story whose function isn't stated leaves the door's load not worked out: the row needs review.
- **Pass** only where the width is at least 0.2 in times the most, or 0.15 in times the most where exception 1's
  facts are all stated yes (a sprinkler system per 903.3.1.1, or 903.3.1.2 in Group R, and a voice/alarm system; not
  Group H or I-2). A blank fact reads as 0.2: it never lowers the factor.
- **Never a fail.** A short door needs review instead, for two reasons. The most is a ceiling, not a proven count.
  And a door given as one leaf (`Gordium: Leaves` = 1) may be the narrower opening of a pair with a mullion, whose
  other opening adds capacity the model doesn't show; so even the least can't prove a door short. 1010.1.1's own
  32 in rule still fails a narrow door.
- **Needs review** otherwise: any door short of the factor at its most (a pair's leaves together, assembly seating's
  own factors, a mixed building's Group H or I-2 portion, and Group I-1 with an NFPA 13R system, which counts only in a Condition 1
  facility per 903.2.6 exception 1, not stated, all fall here), and also a
  door with enough where:
  - the building may hold a space the code gives its own egress rules, a covered or open mall among them: 402.8.2.1
    sizes a mall's egress from its gross leasable area, which may be more;
  - the door isn't stated side-hinged (its kind from the door's stated operation): a revolving or power-operated
    door's capacity has limits of its own (1010.3).
- **The 1010.1.1 capacity flag is retired.** It asked a person to check each door's capacity; this rule now answers
  it door by door, so the flag would only repeat it.

**Ramps and exit passageways** are 1005.3.2's other components. Their capacity is each one's own flag, "Ramp width
and capacity" (1012.5.1) and "Exit passageways at least 44 in wide" (1024.2), shown only where the building may have
one. A door row doesn't read those facts: a where-provided feature's No only ever sets rows aside, never helps a pass
(docs/decisions/2026-12-01_where_provided_features.md). The door's load still waits on the model's readings of none
for ramps, alternating tread devices and ship's ladders (accepted with one click on the checklist): until then it isn't worked out
and the row needs review.

**On the test buildings.** The twelve-unit building with its readings of none not confirmed: all 60 door rows need
review (no door's load is worked out while ramps, alternating tread devices and ship's ladders aren't ruled out).
As sent, the architect's Yes for each is stated on Project Information, the same as confirming them (GOD-97's one
click): all 60 pass, the stair doors at 63 occupants at most (12.6 in needed, 33.5 in
given), and the rule passes. The four-unit building stays needs review (its mezzanine fact isn't stated, so no door's
load is worked out).

**Not done.** Ramps and exit passageways aren't measured for capacity (their own flags). Corridors are
1020.3's rule. Stairways are 1005.3.1's. The special-spaces fact is broad: it is yes for a boiler, electrical or
refrigeration machinery room as well as a mall, so a building stating one of those keeps every door in review. A
mall fact of its own (402.8) would let those doors pass; it is a new fact, left for a later PR.
