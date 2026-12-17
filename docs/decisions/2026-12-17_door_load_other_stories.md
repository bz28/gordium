# A door's occupant load when another story's occupants pass through it (GOD-19, 2026-12-17)

**Purpose:** which doors carry another story's occupants and how many of them count toward the door's occupant load (BCNYS 1010.1.2.1's 50), with the law's words.\
**For:** engineers changing routes/serves.py, routes/doors.py or design_checker/occupant_load.py; reviewers.\
**Kept current by:** the engineer who changes how a door's load counts other stories, in that same PR.

**Question.** A door's occupant load (`moe_door_occupant_load`, read by BCNYS 1010.1.2.1's "serving a room or area
containing an occupant load of 50 or more") is the rooms whose egress passes through it (1004.2.1). Some doors also
carry people from another story: the door at the foot of an exit stair, the doors of a corridor an exit stair
discharges into, the doors after a stair that stands in a room. How many of them count?

**Which doors (step 1, routes).** Another story's occupants pass only through the doors on the path from where they
arrive (a room a flight stands in, an exit stair discharging through this story's rooms, or a room a way between
stories not ruled out may stand in) to an exit or its discharge (1004.2.3, 1005.4, 1005.6, 1028.2). Every other door
keeps its own story's load. This was already how `routes/serves.py` picked the doors; what changes is that each such
door now carries, as data, the rooms they arrive in, the levels above and below theirs may come from, and the ways
that may stand anywhere, and says them by name. The levels: those the placed flights reach (a foot of a flight to its
top nosing, within a foot); every level listed where a stair, ramp, alternating tread device or ship's ladder may
stand anywhere. Where only such a way brings them, the reason names the tick that rules it out (Gordium: This house
has no ramps, ... alternating tread devices, ... ship ladders).

**How many (step 2, checker), answered by the law, with one reading shown as two readings.**

- BCNYS 1004.2.3 (p.311): "Other than for the egress components designed for convergence in accordance with Section
  1005.6, the occupant load from separate stories shall not be added."
- 1005.3.1 (p.313): "Where stairways serve more than one story, only the occupant load of each story considered
  individually shall be used in calculating the required capacity of the stairways serving that story."
- 1005.6 (p.314): "Where the means of egress from stories above and below converge at an intermediate level, the
  capacity of the means of egress from the point of convergence shall be not less than the largest minimum width or
  the sum of the required capacities for the stairways or ramps serving the two adjacent stories, whichever is
  larger."
- 1004.2.1 (p.311): "Design of egress path capacity shall be based on the cumulative portion of occupant loads of all
  rooms, areas or spaces to that point along the path of egress travel."
- 1005.4 (p.314): the required capacity "shall not be reduced along the path of egress travel until arrival at the
  public way"; 1028.3 (p.352): the exit discharge's capacity "not less than the minimum width or required capacity of
  the exits being served"; 1028.2 exception 1 (p.352): stairs may "egress through areas ... on the level of
  discharge".

So a door gets two readings, each a sound bound:

- **the least**: its own story's least alone. Another story's occupants may all leave by another way (1005.5 spreads
  a story's capacity over its exits, never its occupants), so none is counted for sure.
- **the most**: its own story's most, plus the largest load of the stories above that may come (1005.3.1, 1004.2.3:
  stories above are never added to each other), plus the largest of the stories below where some may come too
  (1005.6's sum where stories above and below converge). A story's most is its load, the upper of its readings, or
  its proven floor-area ceiling (docs/decisions/2026-11-26_occupant_load_upper_bound.md). Where they may arrive by
  more than one way (two stairs' rooms on the door's path, or a way that may stand anywhere), each story may come by
  its own, so the stories' loads are added instead of the largest taken (1028.3: the discharge's capacity "not less
  than the minimum width or required capacity of the exits being served"). Levels near enough to be one story (under
  7 ft 6 in apart, a split level) are always added together, as the building's greatest story load reads them.
- **never left out**: a level with rooms always counts; a level with no rooms counts unless no flight reaches it (the
  twelve-unit building's roof); a level the flights reach above or below every listed one, or a stated story count
  beyond the levels listed, is an unlisted level whose load isn't known, so the door isn't worked out. Another story's
  occupied outdoor areas (1004.7) aren't in its load: unless the building states none is occupied, the door isn't
  worked out.

**An exit stair's own room where it discharges.** A room a flight stands in, not itself an exit on its story, that
lies wholly within an exit stair's room on a story above, is that stair's enclosure on the level it discharges
through. 1023.1 (p.346): "An interior exit stairway or ramp shall not be used for any purpose other than as a means of
egress and a circulation path", so with no function stated it holds no occupant load of its own (answered by the law);
the people coming down it are counted on the doors after it. On the twelve-unit building this is Stair 2's Level 1
room, which asked for a "function" before.

Adding the discharge story's own occupants to the stair's on the same path (1004.2.1's cumulative load at the level
of discharge) is strong common practice, and the stricter reading; 1004.2.3's literal "shall not be added" would size
the door for the larger of the two alone. Gordium never has to choose: a rule complies only at the most and fails
only at the least, so neither reading can make a false pass, and a door between the two is a review with both
figures shown. A story that may send occupants with no load or ceiling worked out (a level listed with no rooms read,
for instance) leaves the door not worked out, naming that level, never its own story's load alone.

**Open.** None for the architects: the two readings bracket every reading of the sections above (the stricter, added,
wherever which stair brings which story isn't known). Searched: 1004.2 to
1004.2.3, 1005.3 to 1005.6, 1006.3.3, 1010.1.2.1, 1028.1 to 1028.3 (the 2025 BCNYS text in the code cache).
