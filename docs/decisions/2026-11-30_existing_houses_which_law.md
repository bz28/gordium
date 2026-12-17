# Existing houses: which law governs alterations, additions and changes of use (2026-11-30)

**Purpose:** which New York law governs work on existing one- and two-family houses and townhouses, what it asks of the common Ithaca jobs, which parts Gordium can measure from a Revit model, and what Gordium does today. Research only: no rules yet.\
**For:** architects, Ben and the coordinator (the conclusions and the one open question); engineers planning the next parts.\
**Kept current by:** whoever brings in a section named here or drafts a rule from it, in that same branch.

Follows [the Existing Building Code plan](2026-11-29_ny_existing_building_code.md) (which leaves houses for "a later plan") and [which New York code governs](2026-11-22_which_ny_code.md).

## The short answer

- **A house is not under the Existing Building Code.** Work on an existing detached one- or two-family house or townhouse, three stories or fewer above grade plane, is governed by the **2025 Residential Code of New York State (RCNYS)**, and inside it by its **Appendix BO, "Existing Buildings and Structures"**. New York adopted Appendix BO as law; it is not optional.
- **The rule of thumb in Appendix BO:**
  - new work meets the rules for a new house;
  - lawfully built existing parts the work doesn't touch may mostly stay as they are. Nothing lets a feature built against the codes of its day stay (BO102.1.2). And some rules reach untouched parts:
    - smoke alarms for the whole unit (R310.2.2);
    - the Property Maintenance Code's means of egress (BO105.8);
    - the whole building in a change of occupancy (BO107.2);
    - in a Level 2 alteration whose work area is over half the dwelling unit, a two-family house's or townhouse's separation walls, on the work area's side (BO105.2.5);
  - the work may not leave the house less safe or less compliant than before.
- **The Existing Building Code takes over in two cases:**
  - the work takes the house out of the Residential Code: a fourth story above grade plane, a third dwelling unit in a detached house (a townhouse may have three or more units), two units without separate ways out, or another use or occupancy the Residential Code doesn't cover (R102.6.1);
  - the applicant takes the Building Code route for the house (1.5).
- **Most of what matters for these jobs Gordium already measures:** escape windows, stairs, handrails and guards. Ceiling height, smoke alarms and carbon monoxide alarms aren't checked for houses yet. And when a house is said to be existing work, Gordium today gives the new-house answers with no line saying Appendix BO governs. That gap comes first in the next PR.

## Words used here

- **RCNYS:** the 2025 Residential Code of New York State, the code for houses. **BCNYS:** the 2025 Building Code of New York State, for every other building. **EBCNYS:** the 2025 Existing Building Code of New York State, for work on existing buildings the BCNYS covers.
- **Appendix BO:** the RCNYS's chapter on existing houses (PDF pages 964 to 975).
- **Uniform Code:** New York's statewide building and fire law, made of the books above and others; 19 NYCRR is the State's rules that adopt them.
- **Alteration:** "Any construction, retrofit or renovation to an existing structure other than repair or addition that requires a permit" (R202, p.35). **Addition:** "An extension or increase in floor area, number of stories or height" (R202, p.34). **Repair:** "The reconstruction, replacement or renewal of any part of an existing building for the purpose of its maintenance or to correct damage" (R202, p.50). **Change of occupancy:** "A change in the use of a building or portion of a building that involves a change in the application of the requirements of this code" (R202, p.37).
- **Level 1 / Level 2 alteration:** Appendix BO's two classes of alteration. Level 1 replaces or covers materials with ones that "serve the same purpose" (BO105.1.1). Level 2 is "the reconfiguration of space, the addition or elimination of any door or window, the reconfiguration or extension of any system, or the installation of any additional equipment" (BO105.1.2).
- **Reconfiguration of space** (BO103.1): "a change of a space from nonhabitable to habitable or from non-sleeping to sleeping, the installation or removal of walls, or partitions, or any other division of space, or the change in use of a space in which the new use could be considered an increase in hazard as determined by the authority having jurisdiction".
- **Escape window:** an emergency escape and rescue opening (R319): the window or door a person climbs out of, and firefighters climb in through.
- **Answered by the law:** the code's own words settle it; cited. **Gordium's reading:** the words point one way and the sources support it; shown to the architect as a reading, and the City's or the architects' answer replaces it. **Open question:** still unclear after research; it goes to the architects or the City.
- Page numbers are the PDF's pages (the RCNYS's printed page is 23 less; the EBCNYS's 15 less).

## The sources, in the order CLAUDE.md ranks them

1. **The code text.**
   - The 2025 RCNYS (Gordium's copy: `new_york_state/1_source_documents/sources.yaml`, SHA-256 `36490d8c…`), read in full for Chapter 1, R309 to R321 and Appendix BO.
   - The 2025 EBCNYS (`new_york_state_existing_building/`, `92b60daa…`) 101.2 to 101.4.
   - The 2025 BCNYS (`new_york_state_building/`, `729d2db7…`) 101.4.7.
   - 19 NYCRR Parts 1219 to 1227 as adopted, the Department of State's (DOS) rule text of 2025-12-02 (https://dos.ny.gov/system/files/documents/2025/12/rule-text_uniform-code_amended-notice-of-adoption_12-2-25_0.pdf, read 2026-11-30, SHA-256 `dcfd6844…`, the same file `sources.yaml` records).
   - New York's Executive Law §378 (https://www.nysenate.gov/legislation/laws/EXC/378, read 2026-11-30).
2. **NY State's interpretations.**
   - DOS's current code interpretations list (linked from https://dos.ny.gov/code/code-interpretations: https://dos.ny.gov/technical-support?f%5B0%5D=filter_term%3A2946, read 2026-11-30) holds three: 2024-01, 2022-02 and 2022-01. None is on existing houses, Appendix BO or Appendix J, basements, escape windows, stairs, ceiling heights, alarms or a change of occupancy. 2024-01 (2024-05-08) settles the scope edge used below: a building "more than three stories above grade plane in height ... is outside the scope of the 2020 RCNYS and must comply with the 2020 BCNYS".
   - DOS's summary of the 2025 changes, *Notable Changes to the Uniform Code and Energy Code in the NPRM*, presented at the 2025-02-28 Code Council meeting (https://dos.ny.gov/notable-changes-uniform-code-and-energy-code-notice-proposed-rule-makings-nprm-22825, read 2026-11-30), says why Appendix BO looks as it does:
     - "Emergency escape and rescue opening requirements for alterations/repairs of existing basements were moved from Chapter 3 to Appendix BO in order to keep requirements for existing buildings all in one place" (p.3);
     - Appendix BO "was further reorganized to match IRC layout";
     - on sprinklers in additions: "Sprinkler provisions for additions were adjusted to require sprinklers in additions to townhouse units served by public water mains. The provisions for additions to 1- and 2-family dwellings were changed back to the 2020 Appendix J language" (p.4).
3. **Commentary.** ICC's commentary on the same model text (the International Residential Code's existing-buildings appendix) isn't read: ICC's site may not be read by any script (`sources.yaml`). The conclusions answered by the law don't need commentary. The open question (section 6) was searched further on the web (2026-11-30); nothing found settles it.
4. **Other places' codes:** only for the open question (section 6).
5. **Ithaca:** the City enforces the Uniform Code through Chapter 146, Building Code Enforcement, whose stated purpose is enforcement procedures for the Uniform Code, the Energy Code and the Ithaca Energy Code Supplement (eCode360, https://ecode360.com/8387156, read 2026-11-30). No stricter local egress rule for houses was found there. Ithaca's energy supplement isn't egress. Ithaca's zoning (whether a second unit is allowed at all) is Gordium's zoning check, not this note.

## 1. Which law governs

### 1.1 The 2025 code, not the 2020 code (answered by the law)

The 2025 Uniform Code has governed since 2025-12-31.
- R102.6 deems "the effective date of this code" to be "December 31, 2025" (p.26).
- The choice of the 2020 code ended with the transition on 2025-12-30 (https://dos.ny.gov/notice-adoption; `sources.yaml`, `in_force`).
- Gordium checks the 2025 books only.

Under the 2020 code, existing houses were governed by Appendix J, which DOS's summary above names as Appendix BO's predecessor; Appendix BO was "further reorganized to match IRC layout". A permit still running under the 2020 code is out of Gordium's scope.

### 1.2 A house's work goes to the Residential Code, not the Existing Building Code (answered by the law)

- **19 NYCRR §1220.2(a)** (rule text p.5): "the construction, alteration, movement, enlargement, replacement, repair, equipment, use and occupancy, location, removal, and demolition" of detached one-family dwellings, detached two-family dwellings "in which each dwelling unit has a separate means of egress", townhouses, bed and breakfast dwellings and the rest, "not more than three stories above grade plane in height", "shall comply with the provisions and requirements of the 2025 RCNYS". RCNYS R101.2 (p.24) has the same list and adds manufactured homes used as dwelling units (item 7).
- **19 NYCRR §1227.2** (rule text pp.27-28): the EBCNYS governs "the repair, alteration, change of occupancy, addition to, and relocation of existing buildings" (a), except that "buildings and structures listed in subdivision (a) of section 1220.2 of Part 1220 of this Title shall comply with the provisions and requirements of the 2025 RCNYS, except as otherwise provided in subdivision (d) of section 1220.2" ((d)(1)).
- **The EBCNYS's own scope allows it:** 101.2 exception 1 (p.16) says "The provisions of this code or the Residential Code of New York State shall apply" to the same houses. Those words let either book apply; §1227.2(d)(1) is what sends a house to the RCNYS (and see 1.5).

So for an Ithaca house the law is the RCNYS. The EBCNYS's methods, work-area levels and 804 rules (parts a to c3 of the earlier plan) don't apply to it.

### 1.3 Inside the Residential Code, Appendix BO governs the work (answered by the law)

- **R101.2.1** (p.24): "Provisions in the following appendices have been adopted and are made part of this code: ... Appendix BO Existing Buildings and Structures". The State's rules amend Appendix BO (§1220.2(e)(4), rule text p.9), which they wouldn't do to an appendix that wasn't law.
- **R102.6.1** (p.26): "Additions, alterations or repairs to any structure shall comply with the requirements of Appendix BO. All new work shall conform to the requirements for a new structure without requiring the existing structure to comply with the requirements of this code, unless otherwise stated. Additions, alterations, repairs and relocations shall not cause an existing structure to become unsafe or adversely affect the performance of the structure."
- **R102.6.2** (p.26): "No change shall be made in the use or occupancy of any building or structure unless such building or structure is made to comply with the requirements of Appendix BO of this code."
- **BO101.1** (p.964): "Repairs, alterations, additions, change of occupancy, change of use, relocation, and replacement of existing buildings and structures shall comply with the provisions of this code for new construction, except as modified by this appendix."
- **BO102.1** (p.964): the work "shall not make the building any less compliant with this code ... than it was before the work was undertaken". **BO105.3** (p.968): "The work shall not increase the extent of noncompliance or create nonconformity to those requirements that did not previously exist."
- **BO102.1.2** (p.964) limits every allowance for an existing condition: "Nothing in this appendix shall be construed to permit the continuation of existing building features which were installed in conflict with any codes or laws in effect at the time of construction or installation. Additions or alterations shall not be made to an existing building or structure which will cause the existing building or structure to be in violation with any of the provisions of this code." So every "may stay" below is for a lawfully built feature. Examples: an existing stair's width (BO105.10.1), the unaltered parts of a house with an addition (BO106.1's exception), existing stairs in a change of occupancy (BO107.2.2). An unpermitted basement bedroom or a stair built without a permit gets no relief. Whether a feature was lawful when built isn't in the model: the architect states it, and until then the feature is held to the new-house rules.
- **R102.6** (p.26): a house lawfully occupied on 2025-12-31 may stay as it is: "The legal occupancy of any structure existing on the effective date of this code shall be permitted to continue without change, except as required by any provision of this code or by any other provision of the Uniform Code". The Residential Code judges its existing conditions when work is done. The Fire Code, the Property Maintenance Code and the carbon monoxide law bind it anyway (1.6).

### 1.4 When the work takes the house out of the Residential Code, the Existing Building Code governs (answered by the law)

- **R102.6.1**, last sentence (p.26): "Where additions, alterations or changes of use to an existing structure result in a use, occupancy, height or means of egress outside the scope of this code, the structure shall comply with the Existing Building Code of New York State."
- For Ithaca this means:
  - a habitable attic that becomes a fourth story above grade plane (R316.3 counts a habitable attic as a story unless its four exceptions are met, p.98; DOS interpretation 2024-01);
  - a third dwelling unit (R202 DWELLING: "one or two dwelling units");
  - two units without "a separate means of egress" (R101.2 item 2).
- Gordium's decider already handles this edge (`code_scope`).
  - Stated facts that put a building outside the RCNYS send it to the Building Code's law, where the existing-work guard says the EBCNYS governs. Those facts are four or more stories above grade plane, a third unit, or a two-family house with Separate means of egress: No.
  - Where the stories come only from Ithaca's own count, or the facts disagree, it gives needs review instead.
  - Nothing new is needed.

### 1.5 The Building Code route (Gordium's reading)

- §1220.2(d) (rule text p.6) lets an applicant use the BCNYS for a house instead, "provided that ... [the work] complies with all applicable provisions and requirements of the 2025 BCNYS". Gordium already reads this as a stated fact (Gordium: Follows the Building Code).
- **Gordium's reading:** a house taken down the Building Code route is, for work on it as existing, under the EBCNYS. BCNYS 101.4.7 (p.24) says the EBCNYS's provisions "shall apply to matters governing the repair, alteration, change of occupancy, addition to and relocation of existing buildings". §1227.2(d)(1)'s "except as otherwise provided in subdivision (d) of section 1220.2" leaves this path open, and EBCNYS 101.2 exception 1 says "this code or the Residential Code".
- Gordium already does this: a house stated to follow the Building Code is checked under the BCNYS's law, and its existing-work guard applies.

### 1.6 Other law that binds an existing house whatever the work (answered by the law; not brought in)

- **The Fire Code of New York State** (19 NYCRR §1225.2(a), rule text p.22): "all buildings and structures, whether currently existing or hereafter constructed ... shall comply with the provisions and requirements of the 2025 FCNYS". The RCNYS sends carbon monoxide alarms there: "Carbon monoxide alarms shall be provided in accordance with Section 915 of the Fire Code of New York State" (R311.1, p.96).
- **The Property Maintenance Code of New York State** (§1226.2(a), rule text p.25): "all existing buildings ... shall comply". Appendix BO sends every alteration's means of egress there: "Means of egress for buildings undergoing any level of alteration shall comply with the requirements of Section 702 of the Property Maintenance Code of New York State" (BO105.8, p.970).
- **Executive Law §378(5-a):** "every one or two-family dwelling ... shall have installed an operable carbon monoxide detector". It adds that these detectors "are required only where the dwelling unit has appliances, devices or systems that may emit carbon monoxide or has an attached garage".
- Neither the Fire Code nor the Property Maintenance Code is in Gordium's code cache.
  - For a house today, the Property Maintenance Code shows only indirectly, through BO105.8 in the not-checked-yet line.
  - Nothing names the Fire Code (section 5).
  - The next PR should name both in the house's existing-work line.

## 2. What Appendix BO asks, by kind of work

- **Repairs** (BO104.1, BO104.1.1, p.967): new-construction rules "or as permitted by this appendix", done "in a manner that maintains the level of fire and life safety protection provided in the existing building".
- **Alterations** (BO105.1, p.968): new-construction rules except as BO105.2 to BO105.13 permit; "Alterations shall not cause the existing building to become less compliant". Newly built elements "shall comply with the requirements of this code" (BO105.2).
  - **For egress:** Level 2 work areas meet R318 (BO105.8). Stairs, handrails and guards follow BO105.10 (below). Escape windows are needed in existing basements reconfigured "to create habitable space or new sleeping rooms" (BO105.11).
  - **Ceiling heights:** in created habitable space, BO105.9 and R313.1.2.
- **Additions** (BO106.1, p.971): new-construction rules; "Unaltered portions of the existing building shall not be required to comply with this code". But "An addition shall not create or extend any nonconformity in the existing building ... with regard to height, structural strength, fire safety, means of egress" (BO106.1.1).
- **Change of occupancy** (BO107, p.972): where an existing building "is changed to a one or two-family dwelling", it complies with BO107. Alterations made with it comply with BO105. BO107:
  - relaxes existing escape windows (BO107.2.1);
  - sets its own test for existing stairs (BO107.2.2) and its own ceiling heights for habitable space that "exists or is created" (BO107.2.3). These are relaxations against a new house, but requirements on the existing rooms and stairs;
  - requires sprinklers per R309 (BO107.2.6).
- **Smoke and carbon monoxide alarms, any work:** BO102.4 sends smoke alarms to R310.2.2; BO102.5 sends carbon monoxide alarms to R311.1 (p.964).

## 3. The common Ithaca jobs

What the law asks, what Gordium can measure from a Revit model, and what Gordium has today. "In the rulebook" means drafted rules in `new_york_state/5_building_code_rules/drafted/general.yaml`. "A flag" means a brought-in piece listed as not checked yet, which keeps the egress result from ever reading as complying.

### 3.1 Kitchen or bath remodel

- **What applies:**
  - A Level 1 alteration if it only replaces cabinets and fixtures with new ones for the same purpose. Level 2 if walls move, a door or window is added or removed, systems are extended, or "any additional equipment" is installed (BO105.1.1, BO105.1.2).
  - New work meets new-construction rules (BO105.2).
  - **Smoke alarms:** "Where alterations, repairs or additions requiring a permit occur, the individual dwelling unit shall be equipped with smoke alarms located as required for new dwellings" (R310.2.2, p.95). This reaches the whole unit, not only the kitchen. Its exceptions are exterior work (roofing, siding, windows, doors, a porch or deck) and "Installation, alteration or repairs of plumbing or mechanical systems". Battery alarms are allowed (R310.6 exception 2, p.96). Existing areas need not be interconnected or hard-wired where finishes aren't removed to expose the structure (BO102.4 exception 1).
  - **Carbon monoxide alarms:** R311.1 (the Fire Code's 915); BO105.12 (p.970) where a new fuel-burning appliance is added or moved, such as a gas range.
  - **Ceilings (Gordium's reading):** a newly built ceiling is a newly built element (BO105.2), so it meets R313.1: 7 ft in habitable space, 6 ft 8 in in a bathroom. BO105.2 names "elements, components and systems", and ceiling height is the room's, so this is the stricter reading. BO105.9's 6 ft 8 in covers created space only. An existing ceiling left alone may stay (BO102.1.2 aside).
- **Measurable from Revit:** almost nothing of the egress law. The room layout is measurable, and new walls and doors once phases are read.
- **Gordium today:** the egress rules see the existing house as if new (section 5). Smoke and carbon monoxide alarms aren't brought in for houses.
- **Readings:**
  - Whether the work "requires a permit" is the architect's statement, not something to measure. Ithaca's permit rules are in Chapter 146, not brought in.
  - **Gordium's reading:** R310.2.2 exception 2 excuses only work that is plumbing or mechanical and nothing else. A remodel with any other permitted work (walls, electrical, finishes) brings the unit's smoke alarms up to new-dwelling locations. The section is triggered by any alteration "requiring a permit", and the exception takes away only "Installation, alteration or repairs of plumbing or mechanical systems". So the other work still triggers it on its own.

### 3.2 Finishing a basement into habitable space or a bedroom

- **What applies:**
  - A Level 2 alteration: "a change of a space from nonhabitable to habitable or from non-sleeping to sleeping" is a reconfiguration of space (BO103.1, BO105.1.2).
  - **Escape windows:** "Emergency escape and rescue openings complying with Section R319 shall be provided in existing basements undergoing a reconfiguration of space to create habitable space or new sleeping rooms" (BO105.11, p.970). R319.1 (p.102) asks one in the basement, and "Where basements contain one or more sleeping rooms, an emergency escape and rescue opening shall be required in each sleeping room". R319.7 sends alterations of existing basements to Appendix BO.
    - **Answered by the law:** a new basement bedroom needs its own escape window meeting R319 in full: 5.7 sq ft net clear (5 at grade floor), 24 in high, 20 in wide, sill at most 44 in, and an area well with a ladder over 44 in deep.
    - The sprinkler exception (R319.1 exception 3) applies only with a P2904 sprinkler system.
  - **Ceiling height:** "Where a habitable attic or habitable space in a basement is created in an existing building, ceiling height shall not be less than 6 feet 8 inches (2032 mm). Bathrooms, toilet rooms and laundry rooms shall have a ceiling height of not less than 6 feet 4 inches (1930 mm)" (R313.1.2, p.97). BO105.9 (p.970) sets the same heights for "a habitable attic or habitable space" created "in an existing building", not only in a basement. A space that adds floor area, such as an enclosed porch, may instead be an addition (R202 ADDITION), held to R313.1's 7 ft as new construction (BO106.1). Sloped ceilings follow exception 1: 5 ft over the required floor area, and 6 ft 8 in over half of it. At beams, girders and ducts, 6 ft 4 in (exception 2). A new house's 7 ft (R313.1) doesn't apply to created space.
  - **Stairs** (Gordium's reading: BO105.10 is reached by Level 2 alterations only, since BO105.1.1 holds Level 1 work to BO105.2 through BO105.8 and BO105.1.2 gives Level 2 work BO105.2 through BO105.13):
    - an existing basement stair not altered keeps its width (BO105.10.1);
    - if altered, its headroom and landings "shall not be reduced below" what exists (BO105.10.2, BO105.10.3);
    - stairways in the work area need lighting "in accordance with Section R325.7" (BO105.10.5). In this book R325.7 is exterior stairway lighting and R325.6 interior (R318.7.10 cites both, p.101). Gordium reads R325.6 and R325.7 both (section 4);
    - altering any part of a stair brings "a handrail and guard, where required" per "Sections R318 and R320" (BO105.10.6);
    - in work areas, guards follow R321 (BO105.10.7).
  - **Smoke alarms:** R310.2.2 (3.1), and R310.3's locations: "In each sleeping room", "Outside each separate sleeping area in the immediate vicinity of the bedrooms", "On each additional story ... including basements" (p.95).
  - **Carbon monoxide alarms:** R311.1; BO105.12 if a fuel-burning appliance is added or moved.
- **Measurable from Revit:**
  - The escape window's size, sill height, area well and where it opens (rules exist).
  - The room's least ceiling height (measured today for sleeping rooms, as `least_ceiling_height`; no rule reads it).
  - Whether the room is in the basement (the story facts).
  - Whether the room is in the work area (the Gordium: Work area room mark, from the EBCNYS parts).
  - Stair geometry (rules exist).
  - Smoke alarms only if the add-in reads Revit's fire alarm device family instances, which it doesn't yet.
- **Gordium today:**
  - Escape windows: rules R319.1 to R319.4 (`general.r319_*`), measured.
  - Stairs: R318.7 rules, measured.
  - BO105.10's parts and BO105.11 are brought in but not checked yet. BO105.11, BO105.10.5, BO105.10.6 and BO105.10.7 are labeled rules with no rule drafted. BO105.10.1 to BO105.10.4 are labeled flags.
  - R313 (ceiling height) and R310 (smoke alarms) aren't brought in.
  - So a finished basement's escape window is checked, its ceiling height and smoke alarms aren't, and nothing says Appendix BO governs.

### 3.3 Finishing an attic into habitable space

- **What applies:**
  - The same as a basement for ceiling height (R313.1.2, 6 ft 8 in), smoke alarms (R310.3 item 3, "habitable attics") and new stairs (R318.7, as newly built elements: BO105.2).
  - **Escape windows:** R319.1 asks one in every habitable attic and every sleeping room. BO105.11 names only basements, and BO105.1 holds alterations to new-construction rules "except as permitted", and nothing permits leaving an attic's out. **Answered by the law:** a habitable attic needs an escape window.
  - **Is it a story?** A habitable attic is a story above grade plane unless it meets all four of R316.3's conditions (pp.98-99):
    - it is no more than a third of the floor area of the story below (half with a P2904 sprinkler system);
    - it is enclosed by the roof, knee walls and the floor below;
    - its floor doesn't extend beyond the walls below;
    - above a third story, a P2904 sprinkler system is in the attic and the dwelling beneath it.
    - On many Ithaca houses (two stories and a half), a large attic conversion makes a third story. An unsprinklered attic over a three-story house is a fourth story.
  - **Sprinklers:** a house of three stories above grade plane needs a sprinkler system (R309.2, p.95). Alterations to an unsprinklered house are excused "Unless otherwise required in Appendix BO". Appendix BO requires one throughout where "A habitable attic is added to a building creating a third story above grade plane" (BO106.7 item 2). And BO105.13 (pp.970-971) lets "an existing attic ... be altered to create a habitable attic above the second story above grade plane without requiring the installation of a sprinkler system throughout the entire dwelling" only where all three of these are met:
    - the attic and its way out have a limited-area sprinkler system (NFPA 13D or P2904);
    - the attic has escape windows meeting R319;
    - the whole dwelling has a monitored fire alarm system (R310.7, NFPA 72).
    - **Answered by the law:** a habitable attic that is a third story (it fails R316.3's tests) needs a sprinkler system throughout. R309.2 requires one at three stories, and BO106.7 item 2 does for "A habitable attic ... added to a building creating a third story above grade plane". The only alternative is the same three conditions (BO106.7's exception, BO105.13).
    - **Open, and not checked:** an attic that meets R316.3's tests isn't a story, so R309.2 and BO106.7 don't apply. But BO105.13 is worded for "a habitable attic above the second story above grade plane", not "a third story" as BO106.7 is, so it may reach any habitable attic above the second story.
      - One reading: it only exempts attics that would otherwise need a sprinkler system.
      - The other: such an attic always needs a sprinkler system throughout, or the three conditions.
      - Gordium checks neither (BO105.13 is a flag, so the house's result needs review). It is to be researched and, if still unclear, asked when BO105.13 becomes a rule.
  - **A fourth story:** a habitable attic that is a story on a three-story house takes the building out of the RCNYS, so the EBCNYS governs (1.4).
- **Measurable from Revit:**
  - The lowest ceiling height, from a room's ceiling height or its drawn ceiling surfaces. Which part of a sloped ceiling is under 5 ft or over 6 ft 8 in (exception 1's area test) isn't measured yet (`rooms.py`).
  - The attic's floor area against the floor below (the rooms drawn on each level).
  - Escape windows and stairs.
  - Sprinkler and fire alarm systems are not in the model. Gordium: Sprinkler system states a system installed throughout (NFPA 13, 13R, 13D). Nothing yet states a P2904 or limited-area system, or an R310.7 monitored fire alarm, which BO105.13, BO106.7's exception and R319.1 exception 3 need.
- **Gordium today:**
  - Measured: escape windows for habitable attics (`general.r319_1_habitable_attic_escape_opening_operable`), stairs, guards.
  - Not checked yet: BO105.13, and R316.2 (a habitable attic's floor area and ceiling height "in accordance with" R312 and R313).
  - Not brought in: R313, R310 and R309.

### 3.4 A rear addition

- **What applies:**
  - The addition is new construction (BO106.1). "Unaltered portions of the existing building shall not be required to comply". Work inside the existing house follows BO104 and BO105 (BO106.1.2).
  - **Escape windows:** "Where dwelling unit additions contain sleeping rooms, an emergency escape and rescue opening shall be provided in each new sleeping room", and in a new basement unless an existing basement's escape window serves it (R319.6, p.103).
  - **Not making the house worse:** the addition "shall not create or extend any nonconformity in the existing building ... with regard to ... means of egress" (BO106.1.1). For example, it may not wall in an existing bedroom's escape window so that the window no longer opens to a yard (R319.1: it must "open directly into a public way, or to a yard or court").
  - **Smoke alarms:** an addition requiring a permit brings the unit's smoke alarms to new-dwelling locations (R310.2.2; a porch or deck is excepted).
  - **Carbon monoxide alarms:** BO106.6, for a new fuel-burning appliance or attached garage.
  - **Sprinklers:**
    - BO106.7, if the addition creates a third story or grows an existing third story by more than 10 percent;
    - for a townhouse, BO106.7.1: a new townhouse unit, or an addition growing a unit's floor area by 50 percent or more, is sprinklered throughout per R309.1 (its exception: under three stories with no public water main available).
- **Measurable from Revit:** everything R318 to R321 measures in the addition. That an existing escape window now opens into the addition rather than a yard (the opens-to-a-yard rule, `general.r319_1_escape_opening_opens_to_public_way_or_yard`). Stories and floor areas.
- **Gordium today:** the R318 to R321 rules measure the addition and the existing house alike. A fail on an existing part the addition doesn't touch may be no fail under BO106.1's exception (a false fail, never a false pass).
- **Since the rear addition (2026-12-01):** rooms marked Gordium: Addition have their ceiling height checked against R313.1 (BO106.1), and a stair every room of which is so marked keeps its passes of the stair rules the house guard would hold; BO106.6 and BO106.7.1 are brought in as flags ([the rear addition](2026-12-01_rear_addition.md)).

### 3.5 Adding a second unit (one-family to two-family)

- **A change of occupancy (Gordium's reading, strong).** R202 makes it one where the change "involves a change in the application of the requirements of this code". A second unit does: dwelling-unit separation (R302.3), an egress door for each unit (R318.2), the scope's "separate means of egress" (R101.2 item 2). BO107.2's exception treats the reverse, "from a two-family dwelling to a one-family dwelling", as a change of occupancy too. DOS's interpretation 2022-02 is on two-family dwellings but not on conversion.
- **What applies:**
  - BO107 and, for the alterations made with it, BO105 (BO107.1, p.972). New-construction rules apply except as BO107 relaxes them (BO101.1).
  - **Fire separation:** the two units separated by 1-hour assemblies, or half an hour with a P2904 sprinkler system throughout (R302.3.2, p.80), continuous between the units (R302.3.3).
  - **A way out for each unit:** an egress door for each dwelling unit (R318.2). Each unit's "separate means of egress" (R101.2 item 2); without it the building leaves the RCNYS (1.4).
  - **Existing escape windows** "need not meet the requirements of this code where such openings were lawfully in existence at the time of the adoption of this code" (BO107.2.1). New bedrooms need R319 in full.
  - **Existing stairs may stay** if riser times tread is 70 to 80 sq in, risers are 9 in at most, varying 3/8 in at most, headroom is 6 ft 6 in (6 ft 4 in for occasional-use basement and attic stairs), and width is 30 in (BO107.2.2, p.972). New stairs meet R318.7.
  - **Ceiling heights,** for every habitable room, existing or new: "Where a habitable attic or habitable space exists or is created in an existing building, ceiling heights shall be not less than 6 feet 8 inches", and bathrooms, toilet rooms and laundry rooms "shall have an existing ceiling height of not less than 6 feet 4 inches" (BO107.2.3). So an existing 6 ft 2 in attic bedroom fails in a conversion.
  - **Sprinklers** "in accordance with Section R309" (BO107.2.6). **Gordium's reading:** a converted house of three stories above grade plane needs one (R309.2). R309.2's exception 1 excuses "additions or alterations", not a change of occupancy, and it yields to what Appendix BO requires.
  - **Smoke alarms:** in each unit, at new-dwelling locations (BO101.1, R310.3).
- **Measurable from Revit:** BO107.2.2's existing-stair test is all geometry (riser, tread, their product, variation, headroom, width), as are each unit's egress door, the escape windows and ceiling heights. The fire separation's rating is stated, not measured; Chapter 7's plan does the same for the BCNYS.
- **Gordium today:**
  - The decider reads a two-family house's "Separate means of egress" as stated (No sends it to the Building Code's law).
  - The R318.2 egress door rules check each dwelling unit.
  - BO107.2.1 and BO107.2.2 are flags, so an existing stair is held to R318.7: a false fail, never a false pass.
  - R302.3 isn't brought in (it isn't egress).
- **Since the change of occupancy (2026-12-01):** with Gordium: Change of occupancy stated for a house stated existing, every room's ceiling height is checked against BO107.2.3's 6 ft 8 in, an existing escape opening's or stair's fail that BO107.2.1 or BO107.2.2 may spare needs review (never a pass), and in a house made two units a bedroom with no escape opening or a window with no fall protection keeps its fail; R302.3 is brought in as flags ([the change of occupancy](2026-12-01_change_of_occupancy.md)).

### 3.6 Replacing windows

- **What applies:**
  - Exterior work: no smoke alarm upgrade (R310.2.2 exception 1).
  - **Two reliefs for a replaced escape window:**
    - R319.5 (p.103) exempts it from all of R319.2 (size, sill height, the path under a deck) and R319.4.4 "provided that the replacement window ... is the manufacturer's largest standard size window that will fit within the existing frame or existing rough opening" (same style or a larger opening) and "is not part of a change of occupancy";
    - BO105.2.3 (p.968): "The replacement of emergency escape and rescue opening windows in conformance with the code in effect at the time of construction shall not require compliance with Section R319".
  - "Minor reductions in the clear opening dimensions of replacement doors and windows that result from the use of different materials shall be allowed" (BO105.2.2).
  - Window fall protection per R321.2 (BO102.6.3). Safety glazing per R324 (BO102.6.2; not egress, not brought in).
- **Measurable from Revit:** the window's net clear opening, its sill, and its height above the ground outside (for fall protection). Whether it is a replacement, its manufacturer's largest standard size, and the code it was built under are not in the model: stated, or a person's check.
- **Gordium today:** a replacement window is measured as a new escape window: a fail may be a false fail (the reliefs), never a false pass. R319.5 and BO105.2.3 are flags. R321.2.1 (fall protection) is not checked yet.

### 3.7 Replacing or altering stairs

- **What applies:**
  - A newly built stair meets R318.7: riser at most 8 1/4 in, tread at least 9 in, headroom 6 ft 8 in, width 36 in (R318.7.1 to R318.7.5, pp.100-101).
  - Two reliefs:
    - R318.7.9 (p.101): "Alterations to existing stairs shall not be required to comply with the requirements of this code where the existing space and construction does not allow a reduction in pitch or slope";
    - BO105.10.4 (p.970): "An existing stairway shall not be required to comply with Section R318.7.5 where the existing space and construction does not allow a reduction in pitch or slope. Where risers are added to an existing stair, the tread and riser dimension of the added risers shall match the existing stair."
  - In a Level 2 alteration, altering a basement stair may not lower its headroom or shrink its landings below what exists (BO105.10.2, BO105.10.3).
  - Altering any part of a stair brings its handrail and guard to R318 and R320 (BO105.10.6); guards in work areas follow R321 (BO105.10.7).
  - **In a historic building** (Ithaca has several historic districts), the reliefs are wider:
    - "Stairways shall be accepted without complying with the handrail and guard requirements" (BO109.8.5);
    - existing stair widths stand where, in the building official's opinion, a person can pass (BO109.8.1);
    - whether a building is historic (R202) is stated, not measured.
  - **Which class of work the job is matters,** since (Gordium's reading, above) BO105.10 is reached only by Level 2 work:
    - a stair replaced on its own because it is worn or damaged may be a *repair*. But BO104.1 says "Repairs include the patching or restoration of materials, elements", which a full replacement hardly is. R202 REPAIR is "The reconstruction, replacement or renewal of any part of an existing building for the purpose of its maintenance or to correct damage". Repairs follow BO104: new-construction rules "or as permitted by this appendix";
    - a stair replaced on its own with a new one for the same purpose reads as a *Level 1* alteration: "the removal and replacement ... of existing ... elements ... using new ... elements ... that serve the same purpose" (BO105.1.1). Level 1 work is held to BO105.2 to BO105.8, and BO105.2 holds newly built elements to "the requirements of this code";
    - a stair rebuilt as part of a larger job, such as finishing the basement, is part of a Level 2 alteration, which BO105.2 to BO105.13 govern, BO105.10.4 included.
- **Measurable from Revit:** all of R318.7's geometry (rules exist). What the stair was before only if the model holds both phases.
- **Gordium today:** R318.7's rules measure the stair as new. BO105.10's parts and R318.7.9 are not checked yet.
- **Open question:** whether a stair *replaced* in the same tight opening gets R318.7.9's or BO105.10.4's relief (section 6, and `docs/questions_for_architects.md` 4.13). Whether "the existing space and construction does not allow a reduction in pitch" is the code official's judgment either way, so Gordium never passes a stair on it.

## 4. Readings of misprints in Appendix BO

Each is Gordium's reading, with its evidence, to be shown to the architect as a reading once the section is checked. The README of `new_york_state/` already notes the first three (the first and third as not egress, noted only); the fourth and fifth are new here.

1. **BO107.2's exception** sends a two-family-to-one-family change's alarms to "Section BO109" (historic buildings, no alarm rule). Gordium reads BO102.4 and BO102.5, the appendix's only smoke and carbon monoxide alarm sections.
2. **BO108.4 item 2** says "R311.7" (the model code's number for stairways; in this book R311 is carbon monoxide alarms). Gordium reads R318.7.
3. **BO105.9's and BO107.2.3's exception 1** print "6 feet 8 inches (2134 mm)". Gordium reads 6 feet 8 inches (2032 mm). The same section's main text and R313.1.2's exception 1 print 2032 mm; 2134 mm is 7 feet, R313.1's new-house figure.
4. **BO105.10.6** says that where a stair is altered, "a handrail and guard, where required, shall be provided in accordance with Sections R318 and R320". In this book R320 is handrails and R321 is guards. Gordium reads the guard as held to R321: BO105.10.7 says "In work areas, guards shall be designed and installed in accordance with Section R321", and R318.7 has no guard provisions of its own. Whether R321 was meant in BO105.10.6 itself (a misprint) or R318 was named for R318.7.8's handrail requirement doesn't change the result.
5. **BO105.10.5** sends work-area stairway lighting to "Section R325.7", which in this book is exterior stairway illumination; interior stairways are R325.6 (p.109), and R318.7.10 cites both. The model code's numbers were renumbered in this book; Gordium reads R325.6 and R325.7 both, so an interior basement stair in the work area is lit as R325.6 asks.

## 5. What Gordium does today for a house that is existing work, and the gap

*Brought up to date 2026-12-17: this section first described the state before the guard below was built.*

- **The Setup question "New building, or work on an existing building?"** is asked of every project, and for a house it now matters. The Residential Code's law has its own guard (`_apply_house` in `design_checker/existing_work.py`):
  - **stated a new house:** the Residential Code's answers stand, and Appendix BO's own rules don't apply;
  - **stated existing:** one line says Appendix BO governs the work, and every pass of a rule Appendix BO can make stricter (the walk's records) needs review, saying so (`HOUSE_EXISTING_PASS`: "The Residential Code's limit is met, but this is an existing house: Appendix BO governs this work and can be stricter here (…). Gordium doesn't check it yet: a person checks"). Fails stand;
  - **not stated:** one line asks, and the same passes need review (`HOUSE_UNSTATED_PASS`).
- **So the row-level false passes this section used to list are closed:** an altered basement stair's headroom or landings reduced to the new-house minimum (BO105.10.2, BO105.10.3) and risers added that meet R318.7.5 but don't match the existing stair (BO105.10.4) pass R318.7 and then need review, on a house stated existing or not stated.
- **The lifts, which keep a pass only where the marks show Appendix BO can't reach it:**
  - a stair whose rooms are all marked out of the work area: built and tested, but **off** (`STAIR_LIFT = False`), since BO105.10.2 to BO105.10.4 turn on the stair being altered, not on the work area (question 4.15 of `docs/questions_for_architects.md`);
  - a stair every room of which is marked in an addition: on (`ADDITION_KEPT`, the rear addition), as new construction (BO106.1); **except** a flight that meets a flight of the existing house (or one that does) at one level in one room: it may carry on an existing stair, whose added risers BO105.10.4 asks to match, which R318.7.5.1 (within one flight) doesn't check, so its passes need review like the existing stair's (`work_area.stairs_meeting_existing`, 2026-12-17; question 4.17);
  - a sleeping room on a story wholly out of the work area: R319.1's fail needs review (BO105.11);
  - window replacement, change of occupancy and bed and breakfast: their own lifts (the module's docstring and their decision notes).
- **Still not shown by a model of one state:** anything the work makes "less compliant than it was" (BO102.1, BO105.3), and the Property Maintenance Code's Section 702 (BO105.8). The guard's needs-review lines cover them for the rules Appendix BO can tighten.
- **Not brought in, so not checked and not listed by name:** smoke alarms (R310), carbon monoxide alarms (R311, the Fire Code's 915), sprinkler systems (R309) and the dwelling-unit separation (R302.3). Ceiling height is brought in for the rooms Appendix BO and an addition reach (R313.1.2 and BO105.9 for work-area rooms, R313.1 for addition rooms, BO107.2.3 in a change of occupancy).
- **The false fails this section listed now need review where the marks show them:** an existing basement's sleeping room with no escape window, on a story wholly out of the work area (BO105.11, above); an existing stair in a change of occupancy, within BO107.2.2's limits or perhaps within them; an escape window marked a replacement (R319.5, BO105.2.2, BO105.2.3). Without those marks the fail stands (never a pass).

## 6. The one open question

**A stair torn out and rebuilt in the same tight opening: is it an "existing stair" for the reliefs?** (`docs/questions_for_architects.md` 4.13.)

- **The two reliefs differ in reach:**
  - R318.7.9 (p.101), for any work that is an alteration: "Alterations to existing stairs shall not be required to comply with the requirements of this code where the existing space and construction does not allow a reduction in pitch or slope" (how much it relieves is a reading: all of the code's stair requirements by its words, or only what pitch governs, the risers and treads, since Appendix BO treats width, headroom and landings apart, BO105.10.1 to BO105.10.3);
  - BO105.10.4 (p.970), reached only by a Level 2 alteration (such as finishing a basement): "An existing stairway shall not be required to comply with Section R318.7.5 where ..." (risers and treads only).
  - Neither says whether a stair torn out and rebuilt in the same opening is an existing stair.
- **For "no" (a rebuilt stair meets the new-stair rules):**
  - BO105.2 holds "Newly constructed elements" to "the requirements of this code".
  - A stair replaced on its own is a repair (R202 REPAIR) or a Level 1 alteration (BO105.1.1). Neither reaches BO105.10.4.
  - If it is a repair, R318.7.9's relief, for "Alterations", doesn't reach it: R202 ALTERATION excludes repair. A repair takes "the applicable provisions of this code for new construction or as permitted by this appendix" (BO104.1). (But see "yes": BO104.1's repairs are "patching or restoration", and BO105.1.1 calls "removal and replacement" an alteration.)
- **For "yes" (the reliefs can reach a rebuilt stair):**
  - The Building Code, whose stair rule uses the same model words, points replacements to the existing-stairway relief: "See Section 503.1 of the Existing Building Code of New York State for the replacement of existing stairways" (BCNYS 1011.5.2 exception 4, p.332). EBCNYS 503.1 exception 1 (p.43) says only "An existing stairway shall not be required to comply". So in the State's own books the "existing stairway" wording is read as covering a replacement.
  - R318.7.9's title is "Stairways in existing buildings", not "existing stairways".
  - A stair torn out and replaced is "removal and replacement", which BO105.1.1 calls a Level 1 alteration, not a repair (BO104.1: "patching or restoration"). So R318.7.9's "Alterations" can reach it.
  - The purpose: the reliefs exist because a tight existing opening can't take a gentler stair, as true of a rebuilt stair as of an altered one.
- **Neutral:**
  - The EBCNYS also spells it out for a change of occupancy classification: "Any stairway replacing an existing stairway within a space where the pitch or slope cannot be reduced because of existing construction shall not be required to comply with the maximum riser height and minimum tread depth requirements" (1011.5.1 exception 3, p.75; 1011.5.2 exception 1, p.76).
  - Minnesota rewrote the model exception itself. Its exception 1 lets "An existing stairway" stay within limits of its own, a rise of 8.25 in and a run of 9 in, and drops the pitch condition. It then added "The replacement of an existing stairway may maintain its original rise and run if compliance with exception 1 is technically infeasible" (Minnesota Rules 1311.0503 subp. 1, https://www.revisor.mn.gov/rules/1311.0503/, read 2026-11-30). Having changed the words, it says little about what the model words reach.
- **Searched with no answer:** no DOS interpretation covers it (list read 2026-11-30). ICC's commentary isn't read.
- **Why ask:** this is common in Ithaca, with steep basement stairs in old houses. The City's building division decides whether the space "does not allow" a gentler stair, case by case.
- **Gordium today:** a rebuilt stair is checked as new, because the reliefs aren't checked yet, and never passes on one. Once a stair can be stated as rebuilt in a tight opening, the open question gives NEEDS REVIEW until it is answered.

## 7. What comes next

The next PR, proposed separately to the coordinator, would let Gordium check one job end to end: a finished basement bedroom (escape window, ceiling height, smoke alarms). It starts with the house side of the existing-work guard, since that closes the false passes in section 5.

## Status

Researched and written 2026-11-30. No rules, no code.
