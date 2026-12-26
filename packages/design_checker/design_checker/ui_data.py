"""What the rebuilt results pane reads beyond today's fields (the UI polish design Ben approved on 2026-11-23,
changes C1 to C9; docs/revit/checker_ui_data.md says each field). Presentation only, plain code, no AI.

Nothing here reads or changes a status, a verdict or a figure: every field is new, set beside the old ones (so the
add-in on main reads exactly what it read before), and each is worked out from what the answer already says (the
row's causes, its reason, its rule's sources, the law's contents list), never guessed. Where something can't be told,
the field is left out or says so, never filled in.

New fields on an item:

  asks        (C1, C2, C3, C5) on a row in review: one entry per thing it asks of the architect, in order, each
              {kind, key, headline, why, elements, field?, fields?, measure?, rooms?, questions?, depends_on?}.
              depends_on: on a follow-up question, the question it hangs on (depends_on() below).
              owner (GOD-18), on an ask that blocks the row (a mark, a model fix, a survey, a measure): "you" (the
              model to fix or a fact to state) or "gordium" (Gordium can't measure this yet: its headline says so,
              never "Fix the model"), from the reviewed table blockers.yaml; stop: the route reason its words carry
              (model_measurement/routes/stops.py), where they carry one. None on a decision or a question of the law.
              kind: "mark" (state a fact or set a mark: `field` names the description's field that answers it, so a
              host names its own mark; a field starting "facts." or "building." is a project question), "fix_model"
              (the model, as `why` says: `elements` the element ids to show), "survey" (the lot needs a survey),
              "measure" (Gordium doesn't read or measure this yet: a person works it out by hand), "decide" (a person
              decides: a flag rule, a reading to confirm, the law's own review condition, a person's check whose quoted
              words leave it to judgment), "confirm" (a person's check of the design against the code's words, for
              what Gordium doesn't decide: one key per section of the code, `topic` its name: person_check()),
              "open_question" (the law reads more than one way and the readings disagree). headline: what to do, in
              a few words; why: the
              checker's words for it, whole (today's cause words, or one part of the row's reason: a zoning
              row's reason is read as data, its `stops` (present.reason_parts), never from its words). key: rows sharing a key ask
              the same thing.
  in_code     (C6) on a row of a rule: where it is in its document, {document, file, chapter, chapter_title, section,
              section_title, piece, piece_title}: the chapter (an ICC book) or article (the zoning chapter), the
              section as the book's contents list it ("1006", "§325-8"), and the part the rule's first quote is in
              ("1006.2.1", "Table 1006.2.1", "§325-8A"). A part not known is null.
  rule_name   (C8) on a row of a rule: the rule's name without its part and without the law and section in it
              ("Two exits over 10 occupants or a 75-ft common path, I-4"; the section is in in_code).
  limit_words (C9) on a row whose limit isn't worked out yet ("—"): "Limit depends on dwelling units", naming the
              facts or measures the limit reads that the row has no value for.

  check_set   on a row of a rule: the check set it is in (rule_format/check_sets.py: a zoning rule's "zoning", a
              state law's by where its first quote is in its book), a key of the view's check_sets; on a place's own
              line of what it doesn't check yet (its not_checked_yet.yaml: "gap.", "release."), the place's set, as
              its rules (the calm pane, docs/decisions/2026-12-07_calm_pane.md: zoning's "not checked yet" lines
              stood under "Other results" with Zoning off). Left out for any other row of no rule, which the pane
              always shows. Words only: the pane filters what it lists first by it; nothing reads it for a verdict
              (docs/decisions/2026-11-29_check_sets.md).
  fixed_on    on a row of a rule for each part that carries one: how the result is fixed in the model, "type" (edit the
              element's type: every instance changes) or "placement" (move, flip or re-place this one); the pane splits a
              group of repeated results by Revit type or by level (GOD-17, rule_format/fixed_on.py), and names what a
              group counts from the row's own `part` ({part, id, name}: "2 stair runs"). Display only.

New fields on the view:

  check_sets  the sets and phase presets, in the pane's order: {sets: [{key, name, covers}], presets: [{key, name,
              sets}]} (rule_format/check_sets.yaml; "All" is every set).

  contents    (C7) one entry per law in the answer (zoning first): {key, document, file, title, chapters: [{number,
              title, coverage, sections: [{number, title, coverage, pieces: [{id, title, coverage, rules}]}]}]}, every
              chapter (article) and section of the document from its contents list (2_extracted_text/*.contents.jsonl),
              with Gordium's coverage: "rules" (rules check it), "flag" (flag rules raise it for a person), "not_checked_yet"
              (labeled rule or flag, no rules yet), "not_for_checking" (brought in, nothing in it to check: a definition,
              a reference) or "not_brought_in" (not extracted: Gordium hasn't read it).
"""

import ast
import re

from rule_format import check_sets, formula

from design_checker import blockers, code_scope, existing_work, occupant_load, panel_data, present

MARK, FIX_MODEL, SURVEY, DECIDE, MEASURE, OPEN_QUESTION, CONFIRM = ("mark", "fix_model", "survey", "decide",
                                                                  "measure", "open_question", "confirm")
KINDS = (MARK, FIX_MODEL, SURVEY, DECIDE, MEASURE, OPEN_QUESTION, CONFIRM)

# the headline of a project question, by the field that answers it
HIGH_RISE_FIELD = "building.high_rise_building"      # the fact the model's figure hints at (high_rise_hint.py)
# a row whose occupant load the design increases under 1004.5.1 (stated), its own figure not given (GOD-140)
INCREASE_TAKEN_HEADLINE = "Review the design's increased occupant load (1004.5.1: at most one per 7 sq ft)"
FIELD_HEADLINES = {
    # a "has none" tick is named exactly as Properties shows it, in quotes (GOD-164's live check 4)
    "has_none: basement": f"Tick {code_scope.none_tick_said('basements')} if it has none (a cellar counts as one)",
    "has_none: habitable_attic": f"Tick {code_scope.none_tick_said('habitable attics')} if it has none",
    code_scope.RAMPS_FIELD: f"Tick {code_scope.RAMPS_TICK_SAID} if it has none, inside or out (a walk steeper than 1 in 20 is one, a garage drive people walk out on too)",
    # the where-provided features (code_scope.WHERE_PROVIDED)
    "building.fire_rated_glazing": "Say whether the building has a fire window, or any glass (rated or not) in a fire door, its sidelights or transom (716)",
    "building.special_fire_protectives": "Say whether the building has a fire shutter, a fire protective curtain, a rolling or sliding fire door, or an oversized fire door (716)",
    "building.smoke_barriers": "Say whether the building has a smoke barrier (709)",
    "building.smoke_partitions": "Say whether the building has a smoke partition (710)",
    "building.elevators": "Say whether the building has an elevator, escalator, moving walk or platform lift",
    "building.areas_of_refuge": "Say whether the building has an area of refuge or an exterior area for assisted rescue (1009.6, 1009.7)",
    "building.shafts_or_floor_openings": "Say whether the building has a shaft or another opening through a floor (an enclosed exit access stair counts), its interior exit stairways' enclosures (1023) aside (712, 713)",
    "building.exit_passageways": "Say whether the building has an exit passageway (1024; a stair enclosure extended at grade to the outside door is one)",
    "building.horizontal_exits": "Say whether the building has a horizontal exit (1026)",
    "building.egress_balconies": "Say whether the building has an egress balcony (1021; an exterior walkway or breezeway that unit doors open onto is one)",
    "building.exterior_exit_stairways": "Say whether the building has an exterior exit stairway or ramp (1027)",
    "building.smoke_control_system": "Say whether the building has a smoke control system or a pressurized stair, vestibule or hoistway (909)",
    "building.special_rooms_or_uses": "Say whether the building has any of the special rooms or uses (rooftop or balcony equipment or a roof hatch near an edge, a screened porch, rooms rented out, a garage, a chute, a kitchen hood, a large electrical room...)",
    "building.special_interior_finishes": "Say whether the building uses any of the special interior finishes (exposed foam plastic or foam mouldings, textile or vinyl wall coverings, plastic toilet partitions, heavy timber...)",
    "building.special_door_hardware": "Say whether any door has special hardware (panic hardware, an electric or delayed lock, access control...)",
    "building.alternative_systems": "Say whether the building uses an alternative extinguishing system, smoke detectors for smoke alarms, or photoluminescent or externally lit exit signs (1013.6.2)",
    "building.accessory_occupancies": "Say whether the building has an accessory occupancy (508.2)",
    "building.occupancy_groups": "Set the occupancy group",
    "building.sprinkler_system": "Set the sprinkler system",
    "building.egress_balcony_increase_taken": "Say whether the design takes the egress balcony travel increase",
    "building.building_has_atrium": "Say whether the building has an atrium",
    "building.assembly_fixed_seating": "Say whether any room has fixed assembly seating",
    "building.special_egress_spaces": "Say whether the building has special egress spaces (boiler or electrical rooms, malls…)",
    "building.merchandise_pads": "Say whether the store has merchandise pads",
    "building.r2_sleeping_units": "Say whether the Group R-2 units are all sleeping units, all dwelling units, or both",
    "building.emergency_escape_openings_1031": "Say whether every sleeping room has an emergency escape opening (1031)",
    "building.occupied_outdoor_areas": "Say whether the occupants use outdoor areas (yards, patios, roofs: 1004.7)",
    "building.care_facility": "Say whether anyone outside the household receives care or day care here (308.5)",
    "building.ambulatory_care_facility": "Say whether the building is or holds an ambulatory care facility (Section 422)",
    "building.corridors_within_dwelling_units": "Say whether any corridor is inside a dwelling or sleeping unit",
    "building.emergency_voice_alarm_system": "Say whether the whole building has an emergency voice/alarm communication system (907.5.2.2)",
    "building.high_rise_building": "Say whether the building is a high-rise (an occupied floor or occupiable roof more than 75 ft above the lowest level of fire department vehicle access, 202) or more than 420 ft in building height (403)",
    "building.underground_building": "Say whether any floor level used for human occupancy is more than 30 ft below the finished floor of the lowest level of exit discharge (405.1)",
    "building.stages_or_platforms": "Say whether the building has a stage, a platform or a technical production area (202, 410)",
    "building.aircraft_related_occupancy": "Say whether the building is or holds an airport traffic control tower, an aircraft hangar, an aircraft paint hangar, an aircraft manufacturing facility, a heliport or a helistop (412)",
    "building.service_corridors": "Say whether the building has a service corridor, a fully enclosed passage used for transporting HPM (202, 415.11.3)",
    "building.assembly_spaces": "Say whether any room or space is used for assembly purposes, whatever the building's group (1030.1)",
    "building.existing_building_work": "Say whether this is a new building or work on an existing one (an addition, a renovation…)",
    "building.existing_building_method": "Say which Existing Building Code method the work follows (301.3)",
    "building.alteration_level": "Say the work's alteration level (Level 1, 2 or 3: 602 to 604)",
    "building.change_of_occupancy": "Say whether the work is or includes a change of occupancy (605; a house's, BO107)",
    "building.shared_exits_or_corridors": "Say whether the work area includes exits or corridors more than one tenant shares (804.1)",
    "building.bed_and_breakfast": "Say whether the house is, or the work makes it, a bed and breakfast dwelling (R202, Appendix BO's BO108)",
    "building.previous_occupancy_groups": "Type every occupancy group the building had before the change of occupancy (Table 1011.5)",
    "rooms[].previous_occupancy_group": "On each room whose use changes, type the occupancy group it had before (Table 1011.5)",
    # the work area, each room's own mark (Revit's Gordium: Work area; panel_data.MEASURE_FIELDS)
    "rooms[].in_work_area": "Mark each room in the work area Yes, and every other room No (Gordium: Work area)",
    "building.unwalled_covered_areas": "Say whether any story has covered areas with no walls (canopies, covered porches, balconies under a floor)",
    "building.special_height_area_provisions": "Say whether the building uses an exception Chapters 4 and 5 give beyond the height, story and area tables (402, 406.5, 412.2.1.1, 426.1.1, 503.1.1, 504.1, 507, 510, Appendix C)",
    "building.construction_type": "Set the type of construction (IA to VB as 602 classifies it, or more than one type)",
    "building.standpipe_system": "Set the standpipe: None if none anywhere, else its class throughout; blank if partial or mixed (905)",
    "building.smokeproof_enclosures": "Say whether all of the interior exit stairways and ramps are smokeproof enclosures, none is, or some are (909.20, 1023.12)",
    "building.manual_fire_alarm_system": "Say whether the whole building has a manual fire alarm system that activates occupant notification (907.2, 907.5)",
    "building.other_level_egress_into_corridors": "Say whether another level's occupants reach the corridors",
    "building.mezzanines": "Say whether the building has a mezzanine (505.2)",
    "building.occupant_load_increased": "Say whether the design takes 1004.5.1's increased occupant load (up to one occupant per 7 sq ft)",
    "building.loads_not_by_area": "Say whether any area is counted by seats, lanes or actual load (fixed seats, bowling, call centers)",
    "doors[].leaves": "Set each door type's leaves (a pair with a mullion: 1 only at the narrower leaf's clear width)",
    "doors[].hardware": "Set what latches or locks each door (panic hardware, an electric lock with it, a latch, or none)",
    "openings[].stated_well.below_grade": "Say whether each escape opening's bottom is below the ground outside it",
    "openings[].stated_well.area": "Set each escape opening's area well's horizontal area",
    "openings[].stated_well.width": "Set each escape opening's area well's width along the wall",
    "openings[].stated_well.projection": "Set how far each escape opening's area well projects from the wall",
    "openings[].stated_well.depth": "Set each escape opening's area well's depth",
    "openings[].stated_well.ladder": "Say whether each escape opening's area well has a ladder or steps",
    "openings[].stated_well.ladder_width": "Set the inside width of each area well's ladder or steps",
    "openings[].stated_well.ladder_projection": "Set how far each area well ladder's rungs stand out from the wall",
    "openings[].stated_well.rung_spacing": "Set the spacing of each area well ladder's rungs",
    "openings[].stated_well.step_tread": "Set the tread depth of each area well's steps",
    "openings[].stated_well.step_riser": "Set the riser height of each area well's steps",
    "openings[].stated_well.full_height": "Say whether each area well's ladder or steps run its full height",
    "openings[].stated_well.ladder_encroachment": "Set how far each area well's ladder or steps reach into the well",
    "openings[].stated_well.other_encroachment": "Set how far anything else in each area well reaches into it",
    "rooms[].use": "Confirm each room's use read from its function, or set it (Gordium: Use)",
    "rooms[].fire_rating_hours": "Give the corridor walls' fire rating (0 if not rated; Revit takes minutes: 60 for 1 hour)",
    "rooms[].walls_smoke_partitions": "Say whether the corridor's walls are smoke partitions",
    "facts.corner_lot": "Is the lot on two streets? (Corner lot, §325-19C)",
    "facts.lot_surveyed": "Say whether the lot outline is from a survey",
    "facts.ground_is_flat": "Say whether the ground is flat",
    "facts.accessory_dwelling_unit": "Is there an ADU on the lot?",
    "facts.home_occupation": "Is a home business planned? (§325-3B)",
    "building.separate_means_of_egress": "Does each unit have a separate means of egress?",
    "building.townhouse_units": "Are the units townhouse units?",
    "building.stories_above_grade_plane": "Set the stories above grade plane",
    "building.discharge_level_separated_below": "Say whether the level of exit discharge is separated from the areas below at the exit stairway enclosure's fire-resistance rating (1028.2 exception 1.2, 2.1)",
    "building.discharge_vestibule_fire_partition": "Say whether every vestibule a stair discharges through is separated from the rest of the level by a fire partition (1028.2 exception 2.3)",
    "building.nfpa_13r_heights_within": "Say whether the NFPA 13R system is within 903.3.1.2's heights of fire department access (roof to its highest eave or parapet, top floor, lowest floor)",
    "facts.use": "Set the building's use",
    "facts.abuts_r1_district": "Does the lot abut R-1a or R-1b land? (§325-19E)",
    "facts.stream_near_lot": "Is a stream or inlet within 20 ft of the lot? (§325-26)",
    "facts.adu_detached": "Is the ADU detached (its own building)?",
    "facts.adu_existing_building": "Is the detached ADU in an accessory building that already exists?",
    "facts.conversion": "Is it made by converting an existing building? (§325-3B)",
    "facts.primary_buildings_same_use": "Does every primary building hold the lot's use?",
}
# A follow-up question hangs on another: its parent is the fact the setup already waits on before it asks it
# (host_core.facts.ROW_ONLY_FACTS: "is the ADU detached?" only once "is there an ADU?" is answered). The answers to
# the parent that make the follow-up moot (every rule reading it then doesn't apply: its applies_when is false,
# test_ui_data checks each against the rules) are below; a parent missing here (the garage's car count, whose limit
# is the chart's) holds its follow-up back but never makes it moot.
MOOT_WHEN = {"adu_detached": [False], "adus_on_parcel": [False], "adu_bedrooms": [False],
             "adu_existing_building": [False],          # an attached ADU is in no accessory building
             "adu_floor_area": [True], "primary_floor_area": [True]}    # §325-28's size limit is an attached ADU's


def depends_on(field) -> dict | None:
    """{"field": the parent question's field, "moot_if"?: [its answers that make this one moot]} for a follow-up
    question's field ("facts.adu_detached"), else None. The pane holds the follow-up back until the parent is
    answered, and drops it once the parent's answer is one of moot_if."""
    from design_checker.host_core.facts import ROW_ONLY_FACTS
    if not isinstance(field, str) or not field.startswith("facts."):
        return None
    fact = field[len("facts."):]
    if fact not in ROW_ONLY_FACTS:
        return None
    out = {"field": f"facts.{ROW_ONLY_FACTS[fact]}"}
    if fact in MOOT_WHEN:
        out["moot_if"] = list(MOOT_WHEN[fact])
    return out


# the facts the site's own questions answer, by the measuring's stop that asks for them (model_measurement/stops.py)
SITE_STOPS = {"corner_unknown": ["corner_lot"], "two_streets": ["corner_lot"], "one_street_or_two": ["corner_lot"],
              "survey_unknown": ["lot_surveyed"], "ground_unknown": ["ground_is_flat"]}
SURVEY_STOPS = ("not_surveyed",)
OPEN_STOPS = ("readings_differ", "all_street", "rear_on_street", "no_side_line", "no_rear_line",
              "corner_outside_residential", "lines_unclear")
# the ask of a law's "not checked yet" line (egress.NOT_YET_WHY), whose own words, up to their list, run past a headline
NOT_YET_HEAD = "Gordium doesn't check these sections of the "
NOT_YET_HEADLINE = "Review the sections Gordium doesn't check yet"
# ... and where those sections can't be told (egress.NO_COVERAGE): a fixed headline, never cut from its words (an
# exception's "KeyError: 'pieces'" in them; review round 2 of #492's eval fixes)
NO_COVERAGE_HEADLINE = "Review the whole law: Gordium can't tell which sections it doesn't check yet"
# the questions a review asks, for the measures Gordium doesn't measure yet, or couldn't on this model
# (strings.md, Checker reasons)
BY_HAND_QUESTIONS = {
    "space_egress_through_locked_room": "Review: does the path pass through a room that can be locked?",
    "space_egress_through_other_room": "Review: does the path pass through another room?",
    "space_egress_through_electrically_locked_lobby":
        "Review: does the path pass through an electrically locked lobby?",
    "space_egress_through_kitchen_storage":
        "Review: does the path pass through a kitchen, storage room or similar space?",
    "space_egress_sleeping_through_sleeping_or_toilet":
        "Review: does the path from a sleeping area pass through another sleeping area or a toilet room?",
    "story_first_above_or_below_grade": "Review: is this the first story above or below grade?",
    "story_second_above_grade_plane": "Review: is this the second story above grade plane?",
    "story_fourth_or_higher_above_grade_plane": "Review: is this the fourth story above grade plane or higher?",
    "story_dwelling_units": "Review: how many dwelling units are on this story?",
    "space_exit_remoteness_ratio": "Review: are the exits far enough apart (1/2 or 1/3 of the diagonal)?",
    "exit_remoteness_ratio": "Review: are the exits far enough apart (1/2 or 1/3 of the diagonal)?",
    # R318.7.2 exception 1's condition: no mark states it (panel_data.host_states)
    "stair_nosings_under_floor_opening":
        "Review: do a stair's tread nosings run under the edge of a floor opening it passes through?",
}
JUDGMENT = "The code leaves this to judgment: read the words and decide"
JUDGMENT_WORDS = "A judgment call: a person decides (this rule is a flag)."   # project_report.report's words
PERSON_CHECKS = "A person checks this (Gordium doesn't decide it): "            # egress.FLAG_WHY's start
# A person's check (an egress flag: PERSON_CHECKS) is one of two things. Most are the code's words to check the design
# against, for what the model doesn't show (a fire door's label, a rating, how something is installed): `confirm`,
# one card per section of the code (CONFIRM_KEY), a checklist. A few leave the answer to judgment, the architect's or
# the building official's: their quoted words say so (JUDGMENT_TERMS, the first one found in the rule's quotes); those
# stay `decide`, one per rule, worded as a decision (DECIDE_TERM). Wording and grouping only: no status or count moves.
JUDGMENT_TERMS = ("where practical", "practicable", "approved", "acceptable to", "in the opinion of",
                  "to the satisfaction of", "building official", "code official", "reasonable", "reasonably", "adequate",
                  "adequately", "sufficient", "sufficiently")
# The code's stock phrases that hold one of those words but leave nothing to judgment (review round 1), each taken out
# of the quotes before the terms are looked for:
NOT_JUDGMENT = (
    "sufficient to ignite",                    # a fire test's pass line (ASTM E119 / E814)
    "approved agency",                         # BCNYS 202: an established, recognized testing or inspection agency;
    "approved testing agency",                 # its label is there or it isn't (716.2.9, 716.3.5, 806.4); also
    "approved inspection agency",              # said with what it does (716.2.9.2's certificate)
    "approved automatic sprinkler system",     # a sprinkler system as 903.3.1 lists them, stated on Project Information
    "to the building official on request",     # a paper to hand over (804.3), not the official's judgment
    "sufficient for the occupant load",        # a door's capacity, sized by Section 1005's numbers (1010.1.1)
)
DECIDE_TERM = "Decide what the code's “{term}” asks here"
CONFIRM_HEADLINE = "Check the design against the code's words"
CONFIRM_KEY = "confirm:{document}:{chapter}:{section}"
CONFIRM_TOPIC = "Chapter {chapter} · {section} {title}"     # the card's name in the checklist


def _cap(text: str) -> str:
    return text[:1].upper() + text[1:] if text else text


def _clause_head(text: str) -> str:
    """A clause's words up to its first colon, its brackets left out, as a headline ("The street side isn't given";
    "The ground level doesn't meet the buildings" from "the ground level (0.0 ft) doesn't meet the buildings (they
    run from 2.25 to 40.25 ft): check the ground level"). The clause whole is the ask's why."""
    head = text.split(": ")[0]
    while True:
        cut = re.sub(r"\s*\([^()]*\)", "", head)
        if cut == head:
            break
        head = cut
    return _cap(" ".join(head.split()).rstrip(".")) or _cap(text.strip())


# ---- asks ---------------------------------------------------------------------------------------------------

def _measure_name(measure: str, kind: str | None) -> str:
    from design_checker.each_part import _words
    return _words({"for_each": kind}, measure)


def _fact_headline(fact: str) -> str:
    from design_checker.host_core.facts import STATED_FACTS
    field = f"facts.{fact}"
    if field in FIELD_HEADLINES:
        return FIELD_HEADLINES[field]
    said = STATED_FACTS.get(fact)
    if said and said[1] == "yes_no":
        return said[0]                                  # the question as the Setup form asks it
    return "Enter " + (said[2] if said else fact.replace("_", " "))


def _fact_ask(fact: str, why: str, elements=()) -> dict:
    return {"kind": MARK, "key": f"field:facts.{fact}", "headline": _fact_headline(fact), "why": why,
            "elements": list(elements), "field": f"facts.{fact}"}


def _from_cause(c: dict, rule_kind: str | None, not_yet: str | None = None) -> dict:
    """One of panel_data's (or present.law_causes') causes as an ask: the same words as its why, a headline, the
    field that answers it (C1: a building measure by the fact it is worked out from)."""
    from model_measurement.routes.stops import STOPS
    key, words = str(c.get("key") or ""), str(c.get("words") or "")
    # the pane's card for it: the cause's own key, or the one it shares with the same fix on other parts (a model
    # fix's, panel_data.same_fix)
    shared = c.get(panel_data.ASK_KEY)
    base = {"key": shared if isinstance(shared, str) and shared.startswith("model:") and key.startswith("model:") else key,
            "why": words, "elements": list(c.get("elements") or [])}
    for k in ("rooms", "questions", "measure"):
        if k in c:
            base[k] = c[k]
    if c.get("kind") == CONFIRM:     # the design checked against another code's words (panel_data's confirm): one card
        return {**base, "kind": CONFIRM, "headline": str(c.get("headline") or CONFIRM_HEADLINE),
                **({"topic": c["topic"]} if isinstance(c.get("topic"), str) and c["topic"].strip() else {})}
    measure = c.get("measure")
    kind = c.get("kind")
    if key.startswith("unread:"):        # a where-provided feature Gordium can't tell: the model's to fix, or a person's
        fact = key.split(":", 1)[1]
        mark = code_scope.RAMPS_TICK_SAID if fact == code_scope.RAMPS else code_scope.MARK.get(fact, "the feature")
        if kind == FIX_MODEL:
            return {**base, "kind": FIX_MODEL, "headline": f"Fix the model so Gordium can read it ({mark})"}
        if kind == MARK:                 # the architect's own answer can't be read: answer it again
            field = c.get("field") if isinstance(c.get("field"), str) else None
            return {**base, "kind": MARK, **({"field": field} if field else {}),
                    "headline": FIELD_HEADLINES.get(field) or f"Answer {mark} Yes or No"}
        return {**base, "kind": DECIDE, "headline": f"A person checks whether it is one of {mark}'s"}
    if kind == "mark" and c.get("field") == panel_data.USE_FIELD:
        # a room's use read from its function (model_measurement/routes/room_use.py), whatever waits on it (a door's
        # side, a room that may be a corridor, the dwelling units): one card, the room mark Gordium: Use
        return {**base, "kind": MARK, "key": f"field:{panel_data.USE_FIELD}", "field": panel_data.USE_FIELD,
                "headline": FIELD_HEADLINES[panel_data.USE_FIELD]}
    if kind == "mark":
        if key.startswith("fact:") and isinstance(measure, str):
            given = c.get("field") if isinstance(c.get("field"), str) and c["field"].startswith(("building.", "has_none:")) \
                else None
            field = given or code_scope.field_of(measure) or c.get("field")     # the cause's own: on its values
            name = _measure_name(measure, rule_kind)
            # a fact only existing work has, beside a building stated new: its card says how to settle it (GOD-232)
            sign = c.get(existing_work.SIGN_HEADLINE)
            return {**base, "kind": MARK, "key": f"field:{field}", "field": field,
                    "headline": sign if isinstance(sign, str) else FIELD_HEADLINES.get(field) or f"Set the {name}"}
        stated = STOPS["stated_not_given"].split("{what}")[0]
        if key.startswith("mark:") and isinstance(measure, str) and (f := panel_data.field_of_why(measure, words)):
            # a measure a host's mark states (a door type's leaves; a door's hardware, an escape opening's area well
            # where the reason names the field). Never a crash for want of a headline: a KeyError here (the work
            # area's mark had none) left every ask of Europa's 804.5.1.1 and 804.6.2 rows the fallback "A person
            # decides this: see why", six alike on one row
            return {**base, "kind": MARK, "key": f"field:{f}", "field": f,
                    "headline": FIELD_HEADLINES.get(f) or f"Mark the {_measure_name(measure, rule_kind)} in the model"}
        if key.startswith("mark:") and occupant_load.FUNCTION_STATED in words:   # a room's function: its own mark
            return {**base, "kind": MARK, "key": f"field:{occupant_load.FUNCTION_FIELD}",
                    "field": occupant_load.FUNCTION_FIELD, "headline": "Set the room's function"}
        # a corridor's load not bounded for want of the building's other-levels fact: that fact's own mark (a card to
        # set), never "work it out by hand" (the Revit-fields PR for groups 4 and 5 gave it one)
        if key.startswith("mark:") and occupant_load.CORRIDOR_NOT_RULED_OUT.split(" (")[0] in words:
            f = occupant_load.OTHER_LEVELS_FIELD
            return {**base, "kind": MARK, "key": f"field:{f}", "field": f, "headline": FIELD_HEADLINES[f]}
        if key.startswith("mark:") and isinstance(measure, str) and stated in words:
            name = _measure_name(measure, rule_kind)
            return {**base, "kind": MEASURE, "headline": f"Work out the {name} by hand (a person's check)"}
        if key.startswith("mark:") and isinstance(measure, str):
            return {**base, "kind": MARK, "headline": f"Mark the {_measure_name(measure, rule_kind)} in the model"}
        if key.startswith("clash:"):     # a where-provided No (or the no-ramps tick) the model contradicts
            fact = key.split(":", 1)[1]
            mark = code_scope.RAMPS_TICK_SAID if fact == code_scope.RAMPS else code_scope.MARK.get(fact, "the answer")
            return {**base, "kind": MARK, **({"field": c["field"]} if isinstance(c.get("field"), str) else {}),
                    "headline": f"Correct {mark} or the model: they disagree"}
        out = {**base, "kind": MARK, "headline": _clause_head(words) or "Set the mark this asks for"}
        for k in ("field", "fields"):
            if k in c:
                out[k] = c[k]
        return out
    if kind == "fix_model":
        if isinstance(c.get("headline"), str) and c["headline"].strip():   # the fix said by its cause (present.LISTS_PLACED)
            return {**base, "kind": FIX_MODEL, "headline": c["headline"]}
        if key.startswith("rooms:"):
            return {**base, "kind": FIX_MODEL, "headline": _clause_head(words)}
        if key.startswith("model:") and isinstance(measure, str):
            return {**base, "kind": FIX_MODEL,
                    "headline": f"Fix the model so the {_measure_name(measure, rule_kind)} can be measured"}
        return {**base, "kind": FIX_MODEL, "headline": _clause_head(words) or "Fix the model"}
    if kind == "measure_by_hand":
        if isinstance(measure, str) or key.startswith("gap:"):
            m = measure if isinstance(measure, str) else key.rsplit(":", 1)[-1]
            return {**base, "kind": MEASURE, "headline": BY_HAND_QUESTIONS.get(m) or
                    f"Measure the {_measure_name(m, rule_kind)} by hand: Gordium doesn't measure it yet"}
        # a law's "not checked yet" line (`not_yet`: known by the item, never by its words, so its other wording, the
        # sections that can't be listed, egress.NO_COVERAGE, too): its sections, said short (B1: 147 chars), and a
        # person's review (the pane's Architect review), never "Needs you · Measure": nothing in it is measured
        # (live eval of #492, L5; review round 1 of its fixes)
        # (`not_yet`: the line's headline, chosen by the item: its sections listed, or not told)
        if not_yet or words.startswith(NOT_YET_HEAD):
            return {**base, "kind": DECIDE, "headline": not_yet or NOT_YET_HEADLINE}
        return {**base, "kind": MEASURE, "headline": _clause_head(words) or "Review this"}
    # a person decides
    if key == "flag":
        return {**base, "kind": DECIDE, "headline": JUDGMENT}
    if key.startswith("question:"):
        # a question researched to Gordium's reading (rule_format.parts.READING_QUESTIONS `reading`) is a reading to
        # confirm, and one the building doesn't state (`unstated`) is that fact's own card; only the law's open
        # questions are open questions (GOD-140, docs/research/2026-12-21_floor_area_readings.md)
        from rule_format import parts as part_rules
        tags = [t for t in key.split(":", 1)[1].split(",") if t]
        qs = [part_rules.READING_QUESTIONS.get(t) or {} for t in tags]
        if tags and all(q.get("reading") or q.get("unstated") or q.get("taken") for q in qs):
            facts = [q["fact"] for q in qs if q.get("unstated") and isinstance(q.get("fact"), str)]
            if facts:
                f = "building." + facts[0]
                return {**base, "kind": MARK, "key": f"field:{f}", "field": f,
                        "headline": FIELD_HEADLINES.get(f) or "Set the mark this asks for"}
            if any(q.get("taken") for q in qs):  # the design takes 1004.5.1's increase: its own load, by a person
                return {**base, "kind": DECIDE, "headline": INCREASE_TAKEN_HEADLINE}
            return {**base, "kind": DECIDE, "headline": "Confirm the reading Gordium used"}
        return {**base, "kind": OPEN_QUESTION, "headline": "An open question about the law decides this"}
    if key.startswith(("reading:", "has_none:")):
        return {**base, "kind": DECIDE, "headline": "Confirm the reading this depends on"}
    if key.startswith("review_when:"):
        return {**base, "kind": DECIDE, "headline": "The law asks a person to decide here"}
    if words.startswith(PERSON_CHECKS):
        return {**base, "kind": DECIDE, "headline": "Review this: a person decides it"}
    if words == JUDGMENT_WORDS:
        return {**base, "kind": DECIDE, "headline": JUDGMENT}
    return {**base, "kind": DECIDE, "headline": "A person decides this: see why"}


# what a row's own reason part (present.reason_parts: not the measuring's) asks: (kind, headline)
ROW_PARTS = {
    "depends": (OPEN_QUESTION, "An open question about the law decides this"),   # one per question it names
    "readings": (OPEN_QUESTION, "The readings of the law give different answers here"),
    "tax_map": (SURVEY, "Lot lines from a survey settle this (the tax map is good to 2 ft)"),
    "scope": (FIX_MODEL, "Objects on the lot aren't in the check"),
    "named": (DECIDE, "Confirm this reading with the zoning office"),
    "reading_applied": (DECIDE, "Confirm the reading Gordium used"),
    "height_bonus": (DECIDE, "The §325-16C height bonus may raise this limit"),
    "unsettled": (DECIDE, "A person decides this: see why"),
    "flag": (DECIDE, JUDGMENT),
    "review_when": (DECIDE, "The law asks a person to decide here"),
    "review": (DECIDE, "A person decides this: see why"),
    "facts_conflict": (MARK, "Correct the facts that disagree"),
    "words": (DECIDE, "A person decides this: see why"),
    "looked_up": (MARK, "Confirm or change the looked-up fact"),
}
NO_ASK_PARTS = ("use_detail",)          # "Answer when you plan the interior": when to answer; the parts after it ask


def _pick_keys() -> dict:
    """{stop code: its pick's key}: one key for one pick, whether the row's hint or the measuring's stop asks for it,
    read from present's own words for each pick (PICK_MAIN_WHY: the main building's; PICK_ADU_WHYS: the ADU's
    building's), never a second list."""
    from model_measurement.stops import parts_of
    out = {c: "pick:main_building" for c, _, _ in parts_of(present.PICK_MAIN_WHY)}
    out.update({c: "pick:adu_building" for w in present.PICK_ADU_WHYS for c, _, _ in parts_of(w)})
    return out


HINT_KEYS = {present.PICK_MAIN: "pick:main_building", present.PICK_ADU: "pick:adu_building"}
# the measuring's stops that are no fault of the model: a reading Gordium can't follow yet, or the city's files
MEASURE_STOPS = ("reading_unknown", "sloped_ground", "curved_surface", "curved_edge")
DECIDE_STOPS = ("law_missing",)


def _is_pick(key: str) -> bool:
    """Whether the measuring's stop asks the architect to pick something (the main building, the street side):
    its own template says "pick" (model_measurement/stops.py's table, by its key)."""
    from model_measurement.stops import STOPS
    return bool(re.search(r"(^|: )pick ", STOPS.get(key, "")))


def _pick_head(key: str) -> str:
    """A pick's headline: what to pick, from the stop's own template ("Pick the main building")."""
    from model_measurement.stops import STOPS
    m = re.search(r"(?:^|: )(pick [^(:;{]*)", STOPS.get(key, ""))
    return _cap(m.group(1).strip().rstrip(".")) if m else "Pick it again"


def _open_ids(site: dict | None, place) -> list[str]:
    """The site's building objects that aren't closed solids, by the place's own measuring (its _open_ids), else by
    the reader's own problems (each a stop: its key)."""
    from model_measurement.stops import parts_of
    buildings = [b for b in (site or {}).get("buildings") or [] if isinstance(b, dict) and "id" in b]
    finder = getattr(place, "_open_ids", None)
    if finder is not None:
        try:
            return [str(i) for i in finder(buildings)]
        except Exception:
            pass
    return [str(b["id"]) for b in buildings
            if any(c == "open_solid" for p in b.get("problems") or [] for c, _, _ in parts_of(p))]


def _named(site: dict | None, what: str, among: list[str]) -> list[str]:
    """The ids, among `among`, of the objects the measuring names `what` (its name, else its id: its _called)."""
    called = {str(b["id"]): str(b.get("name") or b["id"]) for b in (site or {}).get("buildings") or []
              if isinstance(b, dict) and "id" in b}
    return [i for i in among if called.get(i) == what]


def _stop_facts(code: str, ctx: dict) -> list[str]:
    """The facts a measuring's stop asks the architect for: the site's own questions (SITE_STOPS), else the place's
    table of what each stated fact's absence stops with (its measuring's ASK)."""
    ask_of = getattr(ctx.get("place"), "ASK", None) or {}
    return SITE_STOPS.get(code) or [f for f, k in ask_of.items() if k == code]


def _part_asks(part: dict, item: dict, ctx: dict, objects: list[str], asked: set) -> list[dict]:
    """What one part of a row's reason asks, by its code, never by its words: a measuring's stop by its key (a fact
    the site's questions or the place's table ask for, a survey, an open question, a pick, the model), else the
    row's own part (ROW_PARTS). Every ask carries the row's objects, narrowed only where a better set is known (the
    walls that aren't closed solids)."""
    from model_measurement.stops import STOPS
    code, params, words = part["code"], part.get("params") or {}, part["words"]
    if code in STOPS:
        facts = _stop_facts(code, ctx)
        if facts:
            out = []
            for f in facts:
                if f not in asked:
                    asked.add(f)
                    out.append(_fact_ask(f, words, objects))
            return out
        if code in SURVEY_STOPS:
            return [{"kind": SURVEY, "key": f"stop:{code}", "headline": "The lot area needs a lot outline from a survey",
                     "why": words, "elements": list(objects)}]
        if code in OPEN_STOPS:
            return [{"kind": OPEN_QUESTION, "key": f"stop:{code}:{words}", "headline": _clause_head(words),
                     "why": words, "elements": list(objects)}]
        if code == "open_solid":
            what = str(params.get("what") or "")
            ids = _named(ctx.get("site"), what, ctx.get("open_ids") or [])
            return [{"kind": FIX_MODEL, "key": f"stop:open_solid:{what}", "headline": f"“{what}” isn't a closed solid",
                     "why": words, "elements": ids or list(objects)}]
        if _is_pick(code):
            return [{"kind": MARK, "key": _pick_keys().get(code, f"stop:{code}"), "headline": _pick_head(code),
                     "why": words, "elements": list(objects)}]
        kind = MEASURE if code in MEASURE_STOPS else DECIDE if code in DECIDE_STOPS else FIX_MODEL
        return [{"kind": kind, "key": f"stop:{code}:{words}", "headline": _clause_head(words), "why": words,
                 "elements": list(objects)}]
    if code in NO_ASK_PARTS:
        return []
    if code == "looked_up" and params.get("fact"):
        # no field: the looked-up lot, street or ground is confirmed or changed in the site's own setup (Edit
        # site…), no one fact the description has
        return [{"kind": MARK, "key": f"looked_up:{params['fact']}", "headline": "Confirm or change the looked-up "
                 f"{params.get('name') or str(params['fact']).replace('_', ' ')}", "why": words,
                 "elements": list(objects)}]
    kind, headline = ROW_PARTS.get(code, ROW_PARTS["words"])
    if code == "depends" and params.get("questions"):
        return [{"kind": OPEN_QUESTION, "key": f"question:{q}", "headline": _clause_head(str(q)) or headline,
                 "why": str(q), "elements": list(objects)} for q in params["questions"]]
    out = {"kind": kind, "key": f"{code}:{item.get('id')}:{words}" if kind == DECIDE else f"{code}:{words}",
           "headline": headline, "why": words, "elements": list(objects)}
    if code == "facts_conflict":
        out["fields"] = [f"facts.{n}" for n in item.get("needs") or [] if isinstance(n, str)]
    return [out]


def _zoning_asks(item: dict, ctx: dict) -> list[dict]:
    """A zoning row's asks: each fact it waits on (its `needs`), then what each part of its reason asks, read from
    the parts as data (`stops`: present.reason_parts), never from the words. A part asking for a fact the row
    already asks for is that one ask. Every ask carries the row's objects (as its cause does), narrowed only where a
    better set is known."""
    objects = [o for o in item.get("objects") or [] if isinstance(o, str)]
    needs = [n for n in item.get("needs") or [] if isinstance(n, str)]
    parts = [p for p in item.get("stops") or [] if isinstance(p, dict)]
    why = str(item.get("reason") or "")
    out, asked = [], set()
    for n in needs:
        asked.add(n)
        mine = next((p["words"] for p in parts if n in _stop_facts(p["code"], ctx)), None)
        out.append(_fact_ask(n, mine or why, objects))
    for part in parts:
        out += _part_asks(part, item, ctx, objects, asked)
    hint = item.get("hint")                  # after the parts: a stop asking for the same pick is that one ask,
    if hint in HINT_KEYS:                    # under the hint's own headline (the button the row shows)
        same = next((a for a in out if a["key"] == HINT_KEYS[hint]), None)
        if same is not None:
            same["headline"] = hint.rstrip("…")
        else:
            out.append({"kind": MARK, "key": HINT_KEYS[hint], "headline": hint.rstrip("…"), "why": why,
                        "elements": list(objects)})
    if not out:
        out = [_from_cause(c, None) for c in item.get("causes") or []]
    return _deduped(out)


def _deduped(asks: list[dict]) -> list[dict]:
    """Each key once (its first), in order; the elements of a repeat added to the first."""
    out, by = [], {}
    for a in asks:
        if a["key"] in by:
            first = by[a["key"]]
            first["elements"] += [e for e in a["elements"] if e not in first["elements"]]
            continue
        by[a["key"]] = a
        out.append(a)
    return out


FALLBACK_HEADLINE = "A person decides this: see why"
FALLBACK, FALLBACK_KEY = "fallback", "fallback:"        # a card made because the asks couldn't be worked out


def _fallback_asks(item: dict) -> list[dict] | None:
    """A row in review whose asks can't be worked out (never a crash): one card, a person's to decide, its why the
    row's whole reason (nothing it says lost) and its elements every cause's, never one alike card per cause (Europa's
    804.6.2 rows once carried six "A person decides this: see why" each). None for a row not in review. The card says
    it is one (FALLBACK: true; its key FALLBACK_KEY's), so a scan finds it, never mistaken for a worked-out ask
    (test_ui_data.class_problems: a crash that no card shows was how Europa's KeyError hid, review round 1)."""
    if item.get("status") != present.REVIEW:
        return None
    causes = [c for c in item.get("causes") or [] if isinstance(c, dict)]
    why = str(item.get("reason") or "").strip() or "; ".join(dict.fromkeys(str(c.get("words") or "") for c in causes))
    if not why and not causes:
        return []
    elements = list(dict.fromkeys(e for c in causes for e in c.get("elements") or []))
    return [{"kind": DECIDE, "key": FALLBACK_KEY + why, "headline": FALLBACK_HEADLINE, "why": why, "elements": elements,
             FALLBACK: True}]


def _scope_field(fact: str) -> str:
    """The description's field for a fact the code choice reads: the `building` block's (code_scope.FACTS), else the
    lot facts'."""
    return f"building.{fact}" if fact in code_scope.FACTS else f"facts.{fact}"


def _scope_headline(fact: str) -> str:
    return FIELD_HEADLINES.get(_scope_field(fact)) or "Set " + code_scope.fact_words(fact)


def asks_of(item: dict, ctx: dict) -> list[dict] | None:
    """A row's asks (the module's note), or None for a row not in review."""
    if item.get("status") != present.REVIEW:
        return None
    if item.get("group") == present.LAW_GROUP:
        facts = (item.get("code_scope") or {}).get("ask_facts") if isinstance(item.get("code_scope"), dict) else None
        if facts:                    # which code governs: the facts its ask names, as data (code_scope.ask_facts)
            # the decision's own headline where it gives one (two stated facts that disagree: GOD-12 item 4), else
            # each fact's "Set …"
            said = item["code_scope"].get("ask_headline")
            return [{"kind": MARK, "key": f"field:{_scope_field(f)}",
                     "headline": said if isinstance(said, str) and said.strip() else _scope_headline(f),
                     "why": str(item.get("reason") or ""), "elements": [], "field": _scope_field(f)} for f in facts]
        kind = (ctx.get("rule_kinds") or {}).get(item.get("rule"))
        return _method_first(_deduped([_from_cause(c, kind, _not_yet_line(item)) for c in item.get("causes") or []]))
    return _zoning_asks(item, ctx)


METHOD_FIELD, LEVEL_FIELD = "building.existing_building_method", "building.alteration_level"


def _method_first(asks: list[dict]) -> list[dict]:
    """A row's asks less the alteration level's where it asks the method too (GOD-81): the level is read only under the
    work area method (existing_work.level_read), so while the method isn't settled the method is asked first, never a
    level that would be set aside unread (the Setup form doesn't ask it then either: ExistingWorkFacts.Level). Answered
    Work area, the row asks the level on the next check; any other method takes the rows that read it away. Asks only:
    the row's status is unchanged."""
    if not any(a.get("field") == METHOD_FIELD for a in asks):
        return asks
    # a level given beside a building stated new is part of the contradiction: asked with the method, both settled at
    # once (GOD-232), never one check after the other
    return [a for a in asks if a.get("field") != LEVEL_FIELD
            or str(a.get("why") or "").startswith(existing_work.SIGN_START)]


def _owned(ask: dict, rule_kind: str | None) -> dict:
    """An ask with its owner (blockers.label): "you" or "gordium", its headline a Gordium limit's where it is one."""
    m = ask.get("measure")
    return blockers.label(ask, _measure_name(m, rule_kind) if isinstance(m, str) else None)


def _not_yet_line(item: dict) -> str | None:
    """A law's "not checked yet" line's headline (egress._not_yet_items: known by its id's tail, a twin's "#<law key>"
    taken off as present.law_causes does, or by the sections it opens), or None for any other item: NOT_YET_HEADLINE
    where its sections are listed, NO_COVERAGE_HEADLINE where they can't be told (open sections None)."""
    from design_checker import egress
    iid, opened = str(item.get("id") or ""), item.get("open") if isinstance(item.get("open"), dict) else {}
    twin = "#" + str(item.get("law_key") or "")
    if item.get("law_key") and iid.endswith(twin):
        iid = iid[:-len(twin)]
    if not (iid.endswith("." + egress.NOT_YET_ID) or opened.get("gordium") == egress.SECTIONS):
        return None
    return NO_COVERAGE_HEADLINE if opened.get("gordium") == egress.SECTIONS and opened.get("sections") is None         else NOT_YET_HEADLINE


def judgment_term(item: dict) -> str | None:
    """The first of JUDGMENT_TERMS (in their order) that the row's quoted law says as whole words (its detail's
    quotes, case and line breaks ignored, NOT_JUDGMENT's phrases left out), else None."""
    quotes = (item.get("detail") or {}).get("quotes") if isinstance(item.get("detail"), dict) else None
    text = " ".join(" ".join(str(q.get("text") or "") for q in quotes or [] if isinstance(q, dict)).lower().split())
    # a word split at the end of a printed line ("auto- matic") read whole, so a stock phrase is found as printed
    text = re.sub(r"(\w)- (\w)", r"\1\2", text)
    for phrase in NOT_JUDGMENT:
        text = text.replace(phrase, " ")
    return next((t for t in JUDGMENT_TERMS if re.search(rf"\b{re.escape(t)}\b", text)), None)


def person_check(ask: dict, item: dict, where: dict | None) -> dict:
    """A person's check (an egress flag's ask: why starts PERSON_CHECKS) as what it is (JUDGMENT_TERMS' note): a
    decision, worded as one, when the rule's quoted words leave it to judgment; else the code's words to check the
    design against, `confirm`, keyed by the section the rule is in (`where`: its in_code) so a section's checks are one
    card, named by `topic`. Any other ask is returned as it is. Only kind, key, headline and topic change."""
    if ask.get("kind") != DECIDE or not str(ask.get("why") or "").startswith(PERSON_CHECKS):
        return ask
    from design_checker import set_aside
    if str(ask.get("why") or "").startswith(set_aside.REACHED_HEAD):
        # a row moved to review by two or more groups: that decision, never a judgment word the rule's own quote has
        # (Table 1006.3.4(1)'s "approved" on Table 1006.3.4(2)'s rows, review round 2)
        return {**ask, "headline": set_aside.REACHED_HEADLINE}
    term = judgment_term(item)
    if term:
        return {**ask, "headline": DECIDE_TERM.format(term=term)}
    out = {**ask, "kind": CONFIRM, "headline": CONFIRM_HEADLINE}
    w = where if isinstance(where, dict) else {}
    if w.get("chapter") and w.get("section"):
        out["key"] = CONFIRM_KEY.format(document=w.get("file") or w.get("document") or "", chapter=w["chapter"],
                                        section=w["section"])
        out["topic"] = " ".join(CONFIRM_TOPIC.format(chapter=w["chapter"], section=w["section"],
                                                     title=w.get("section_title") or "").split())
    return out


# ---- the rule's name and its limit ------------------------------------------------------------------------------

def rule_name(item: dict, rule: dict | None) -> str | None:
    """The rule's name without the law and section in it: its title less a last bracket naming its section
    ("… (BCNYS 1006.2.1)"); a zoning row's own name. None for a row of no rule."""
    if not item.get("rule"):
        return None
    if item.get("group") != present.LAW_GROUP:
        return item.get("name")
    title = (rule or {}).get("title")
    if not isinstance(title, str):
        return None
    section = ((item.get("code") or {}).get("section") or "").strip()
    m = re.search(r"\s*\(([^()]*)\)\s*$", title)
    if m and section and section in m.group(1):
        return title[:m.start()].strip()
    return title.strip()


def limit_words(item: dict, rule: dict | None, values: dict) -> str | None:
    """"Limit depends on dwelling units" for a zoning row whose limit isn't worked out ("—"): the facts or
    measures its limit (the right side of the comparison its measure is on) reads that have no value."""
    if item.get("required") != "—" or not isinstance((rule or {}).get("check"), str):
        return None
    from design_checker.check import plain_name
    from design_checker.host_core.facts import STATED_FACTS
    try:
        compares = present._compares(rule["check"])
    except Exception:
        return None
    measure = item.get("measure")
    node = next((c for c in compares if isinstance(c.left, ast.Name) and c.left.id == measure), None) or \
        (compares[0] if compares else None)
    if node is None:
        return None
    try:
        names = sorted(formula.names(ast.unparse(node.comparators[0])))
    except Exception:
        return None
    missing = [n for n in names if values.get(n) is None]
    if not missing:
        return None
    said = [STATED_FACTS[n][2] if n in STATED_FACTS else plain_name(n) for n in missing]
    said = list(dict.fromkeys(said))
    return "Limit depends on " + (said[0] if len(said) == 1 else ", ".join(said[:-1]) + " and " + said[-1])


PLACE_GAPS = ("gap.", "release.")


def _check_set(item: dict, rule, law: bool, folders: dict, data) -> str | None:
    """The check set of a row's rule: zoning for a place's rule, a state law's by where its first quote is in its
    book (its folder's sections files); None for a row of no rule or a rule nothing places. The one line saying zoning
    wasn't checked (code_books.zoning_item: no rulebook at the address, or zoning left out) is zoning's: the pane lists
    it under its Zoning topic, never "Zoning: No results" with the line elsewhere (live eval of Buffalo's 288 Linwood)."""
    from design_checker.code_books import ZONING_ID
    if data is None:
        return None
    if item.get("id") == ZONING_ID:
        return data.get("places")
    # a place's own line of what it doesn't check yet (present.py: "gap." and "release." from the place's
    # not_checked_yet.yaml) is the place's topic, as its rules are: with that topic off it goes under Details, never
    # "Other results" (counted in the verdict all the same: the calm pane's safety rule 1)
    if not law and not item.get("rule") and str(item.get("id") or "").startswith(PLACE_GAPS):
        return check_sets.set_of({}, True, data=data)
    if not item.get("rule") or not isinstance(rule, dict):
        return None
    if not law:
        return check_sets.set_of(rule, True, data=data)
    folder = folders.get(item.get("law_key"))
    return check_sets.set_of(rule, False, check_sets.Locator.kept(folder), data) if folder else None


# ---- adding them to the view ----------------------------------------------------------------------------------

def add(view: dict, *, rules_by_id: dict, laws: list[dict], site: dict | None, values: dict, place=None,
        place_folder=None, documents: dict | None = None, high_rise_hint: str | None = None) -> None:
    """Every new field onto the view's items, and the view's `contents` (the module's note). Never a crash: a field
    that can't be worked out is left out, the rest of the answer as it was. `high_rise_hint`: the model's figure for
    the high-rise question (design_checker/high_rise_hint.py), added to the words of each ask for that fact; it
    decides nothing (the fact stays unstated until the architect answers)."""
    from design_checker import contents as contents_mod
    law_rules = {(law["key"], r.get("id")): r for law in laws for r in law.get("rules") or [] if isinstance(r, dict)}
    rule_kinds = {r.get("id"): r.get("for_each") for law in laws for r in law.get("rules") or []
                  if isinstance(r, dict)}
    try:
        open_ids = _open_ids(site, place)
    except Exception:
        open_ids = []
    ctx = {"site": site, "place": place, "open_ids": open_ids, "rule_kinds": rule_kinds}
    try:
        books = contents_mod.books(laws, place_folder, documents)
    except Exception:
        books = {}
    folders = {law["key"]: law.get("folder") for law in laws}
    try:
        sets_data = check_sets.mapping()
    except Exception:
        sets_data = None
    for item in view.get("items") or []:
        law = item.get("group") == present.LAW_GROUP
        rule = law_rules.get((item.get("law_key"), item.get("rule"))) if law else rules_by_id.get(item.get("rule"))
        try:
            where = contents_mod.in_code(item, rule, books)
        except Exception:
            where = None
        try:
            got = asks_of(item, ctx)
            if got is not None:              # a person's check: a decision, or the code's words by section
                got = _deduped([person_check(a, item, where) for a in got])
        except Exception:            # never a row in review without its asks: a person's to decide
            got = _fallback_asks(item)
        if got is not None:
            if high_rise_hint:
                for a in got:
                    if a.get("field") == HIGH_RISE_FIELD:
                        why = str(a.get("why") or "").rstrip()      # a sentence of its own (marks PR round 2)
                        a["why"] = (why + ("" if not why or why[-1] in ".?!" else ".") + " " + high_rise_hint).strip()
                        a["hint"] = high_rise_hint
            # each with whose fix it is (GOD-18: blockers.py), a Gordium limit never said as a fix of the model
            got = [_owned(a, rule_kinds.get(item.get("rule"))) for a in got]
            for a in got:                # a follow-up question names the one it hangs on
                parent = depends_on(a.get("field"))
                if parent is not None:
                    a["depends_on"] = parent
            item["asks"] = got
        try:
            name = rule_name(item, rule)
            if name:
                item["rule_name"] = name
        except Exception:
            pass
        try:
            words = None if law else limit_words(item, rule, values)
            if words:
                item["limit_words"] = words
        except Exception:
            pass
        if where:
            item["in_code"] = where
        if isinstance(rule, dict) and isinstance(rule.get("for_each"), str) and rule.get("fixed_on") in ("type", "placement"):
            item["fixed_on"] = rule["fixed_on"]      # how it is fixed (GOD-17): the pane splits a group by type or level
        try:                         # the check set the pane sorts it by (never a verdict)
            got_set = _check_set(item, rule, law, folders, sets_data)
            if got_set:
                item["check_set"] = got_set
        except Exception:
            pass
    try:
        if sets_data is not None:
            view["check_sets"] = check_sets.catalog(sets_data)
    except Exception:
        pass
    by_law = {law["key"]: law.get("rules") or [] for law in laws}
    try:
        view["contents"] = contents_mod.listing(
            books, view.get("items") or [],
            rules_for=lambda key: list(rules_by_id.values()) if key == "zoning" else by_law.get(key) or [])
    except Exception:
        view["contents"] = []


def place_documents(folder) -> dict:
    """{file: its sources.yaml entry} of a place's own documents (the zoning chapter's title, for in_code)."""
    from pathlib import Path

    from rule_format.rulebook import load
    path = Path(folder) / "1_source_documents" / "sources.yaml"
    try:
        return {d["file"]: d for d in (load(path) or {}).get("documents") or [] if isinstance(d, dict) and "file" in d}
    except Exception:
        return {}
