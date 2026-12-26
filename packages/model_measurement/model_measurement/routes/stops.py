"""Every reason a route measurement can stop with (it gets no value, and a rule reading it says NEEDS REVIEW), in
one place.

The route code (floor.py, paths.py, remote.py, common_path.py, dead_ends.py, straight.py, areas.py) gives a reason
only through `Stop(key, ...)`, so this table is the whole list: the route tests (tests/test_routes_*.py) make each
one happen. Values read through the interior reader (`interior/read.py`) stop with that table's reasons (`missing`,
`not_a_length`, `not_an_outline` ...), which come through here as the `{reason}` of the part they belong to. The
design: docs/decisions/2026-11-20_route_measurement.md.
"""

# what settles a stair that may be anywhere (routes._stair_points), said with the story facts it stops
STAIRS_TO_DO = ("Gordium can rule out a stair, ramp or ladder within a space only where every stair is drawn (with "
                "Gordium: These are all the stairs ticked) and each stands in a hall shared between spaces, in an exit "
                "such a hall opens into, or in another space such a hall opens into, or where the model says there "
                "are no stairs (\"Gordium: This house has no stairs\" ticked); and only where it says there are no "
                "ramps, alternating tread devices or ship ladders "
                "(\"Gordium: This house has no ramps\", \"Gordium: This house has no alternating tread devices\" and "
                "\"Gordium: This house has no ship ladders\" ticked), since where one of those stands isn't read yet. "
                "\"No stairs\" isn't taken where the model shows the building may have another story or floor: a "
                "second level not marked Gordium: Not a story, rooms or an enclosed area with no room on another level, rooms' floors at "
                "different heights (more than 1/2 in apart), a floor a story's height above or below the ground "
                "stated (or a step, 8 1/4 in, above the ground given at its openings), or a story count of two or "
                "more (stated "
                "with Gordium: Stories above grade plane or Gordium: Stories, or the most the drawing allows), or one "
                "that can't be read. Otherwise a person checks")
# the marks it names (Revit's Gordium.Revit.Reading/Marks.cs; test_routes_dwelling_units checks each is defined)
STAIRS_TO_DO_MARKS = ("Gordium: These are all the stairs", "Gordium: This house has no stairs",
                      "Gordium: This house has no ramps", "Gordium: This house has no alternating tread devices",
                      "Gordium: This house has no ship ladders", "Gordium: Not a story",
                      "Gordium: Stories above grade plane", "Gordium: Stories")

STOPS = {
    # the room a flight of stairs stands in (stair_rooms.py: the Building Code's stair rules, section group 7c)
    "stair_no_nosings": "the flight gives no nosings, so where it stands isn't known",
    "stair_room_unread": "the floor of room {room} can't be read, and it may be the floor under the flight",
    "stair_over_no_room": "nosing {n} of the flight stands over no room's floor",
    "stair_room_exit_unknown": "whether room {room}, under nosing {n} of the flight, is an exit enclosure isn't worked "
                               "out",
    # the description as a whole (every story's route measures need review)
    "description": "the model can't be read for escape routes: {reason}",
    "no_levels": "the model gives no levels: which story each room and door is on isn't known",
    "level_entry": "level #{n} can't be read (a level has an id, a name and an elevation): {reason}",
    "level_twice": "{count} levels have the id {id!r}",
    "no_level": "the {what} {name} doesn't say which story (level) it is on",
    "level_unknown": "the {what} {name} is on level {level!r}, not one of the model's levels",
    "key_left_out": "the model doesn't give its {key}: {words}",
    "id_twice": "{count} {what}s have the id {id!r}",
    # a story (its route measures need review)
    "room_not_read": "the room {name} isn't read: {reason}",
    "room_no_floor": "the floor outline of the room {name} isn't read: {reason}",
    "room_not_on_plan": "the room {name} isn't on the plan where it can be read (not enclosed, redundant or not placed), "
                        "so its floor isn't known",
    "pass_through_refused": "the room {name} is marked as a room an exit route may pass through, but {why}: a route never crosses it, "
                            "so the mark is refused and the room isn't read",
    "not_occupied_refused": "the room {name} is marked not occupied, but it is {why}, whose use is "
                            "occupancy: the mark is refused and the room isn't read",
    "none_occupied": "every room on the story is marked not occupied by the architect: no point subject to "
                     "occupancy to measure from (NFPA 101 7.6.1(1))",
    # floor on no slab where a route may walk (floor.read: every room's `floor_unconfirmed`)
    "floor_unconfirmed": "no slab top was found under part of the floor of {rooms} (an opening in the floor, or a "
                         "floor not read), where a route may walk: no route is worked out over it",
    "floor_not_walked": "the floor of {name} isn't walked: {reason}",
    # a fixture drawn in plan alone (floor._symbol)
    "symbol_pattern_unread": "{name}, drawn in plan alone in {room}: a line's pattern couldn't be read, so which of its "
                             "lines show what stands there isn't known",
    "symbol_not_closed": "{name}, drawn in plan alone in {room}: its solid lines don't close into an outline, so what of "
                         "the floor it stands on isn't known (draw it in 3D, or close its outline)",
    "symbol_unseen_outside": "{name}, drawn in plan alone in {room}: a dashed, hidden or overhead line of it reaches "
                             "past its outline, and what it shows (upper cabinets, a shelf) stands at a height that isn't "
                             "known, so whether a person passes under it isn't known (draw it in 3D)",
    "symbol_fill_outside": "{name}, drawn in plan alone in {room}: a filled region of it reaches outside its lines, and "
                           "whether it is material or marks floor isn't known (draw it in 3D, or outline it)",
    "symbol_face_may_be_floor": "{name}, drawn in plan alone in {room}: a part of its drawing 24 in or more across, "
                                "with a line or a fill inside it, may be floor a person stands on (a U counter's inside, a "
                                "ring counter's well), so what stands there isn't known (draw it in 3D)",
    "floor_slope_ramp": "the room {name} isn't read: its floor's slope is given as {value}, not 0 to 1/20 (steeper is a "
                        "ramp, BCNYS 1012.1, which isn't read as floor)",
    "rooms_overlap": "the rooms {a} and {b} overlap ({area} sq in): which floor is which is unclear",
    "unknown_space": "the enclosed space {name} has no room drawn in it: it may hold the most remote point or a "
                     "route (open question 4)",
    "unknown_space_not_read": "the enclosed space #{n} isn't read: {reason}",
    "unknown_spaces_story": "{n} enclosed areas on {name} have no Room drawn in them{sizes}: any may hold the most remote "
                            "point or a route (open question 4)",
    "door_not_read": "the door {name} isn't read: {reason}",
    "door_sides": "the door gives {got}, not 2 sides (two rooms, or a room and outside)",
    "door_side_items": "the door's sides are {items}: each must be a room id or 'outside'",
    "door_narrow": "the door {name} is {width} in clear, under 24 in: its centre is inside its jambs' 12-in rings",
    "door_side": "a side of the door {name} is {side!r}, which is {what}",
    "door_not_in_wall": "the door {name}'s opening doesn't sit in a wall of the room {room} (its face, at half the "
                        "wall's thickness from its centre, isn't on that room's outline within 1/16 in)",
    "door_same_side": "the door {name} has both its rooms on the same side of its wall",
    "door_within_zone": "the door {name} joins two parts of one floor already joined by a passage: a route could "
                        "pass beside its centre",
    "exit_stair_or_ramp": "the door {name} is an exit to an exterior stair or ramp: travel along it isn't measured "
                          "yet (decision 4)",
    "passage_not_read": "passage #{n} isn't read: {reason}",
    "passage_rooms": "the passage gives {got}, not 2 rooms",
    "passage_room_items": "the passage's rooms are {items}: each must be a room id",
    "passage_to_itself": "the passage joins the room {room} to itself",
    "passage_off": "passage #{n}'s line isn't on the outline of the room {room} (within 1/16 in)",
    "zone_in_pieces": "the rooms {rooms}, joined by passages, don't make one floor (they come apart in {count} "
                      "pieces): check the passages' lines against the rooms' outlines",
    "no_exit": "no door on the story is marked as an exit: exits are marked, never guessed",
    # the story's rooms read, traced without the rooms, spaces and doors left out (floor.without_left_out)
    "no_exit_read": "no door marked as an exit is read in the rooms that are (each door marked an exit opens from a room "
                    "or space left out, or isn't read itself)",
    "room_left_out": "{name} isn't traced: {reason}",
    "way_through_left_out": "no route out of {name} is found among the rooms read ({reason}); its way out may run "
                            "through a room, space or door that isn't read ({names}), so it needs review, never \"no "
                            "route\"",
    # the story measured with its parts left out taken as solid (floor.solid, routes._solid_withheld)
    "solid_story": "the story's farthest point may lie in {names}, which {isnt} read, so the story's own figure isn't "
                   "known; the rooms read are measured round {it}, never through. Why {it} {isnt} read: {why}",
    "solid_beside": "{name} has a door onto {names}, which {isnt} read, so its way out may run through {it} and this "
                    "isn't known. Why {it} {isnt} read: {why}",
    "solid_behind": "{name} reaches no exit among the rooms read but by way of {names} ({which} read) or a room "
                    "beside {it}, so its way out may run through {it} and this isn't known. Why {it} {isnt} read: {why}",
    "solid_ceiling": "a route may cross {names}, which {isnt} read, so this is only the most it can be: it is measured "
                     "round {it}, and a real route may only be shorter. Why {it} {isnt} read: {why}",
    # a space's common path (GOD-152): its sampled figure is shown, the rules read only what is proved
    "common_path_at_most_travel": "the longest common path Gordium finds here is {sampled} ft, but sampling can't "
                                  "prove it is the longest (a common path can grow faster than you walk toward a "
                                  "place where two routes part, then fall to nothing); what is proved is that it is "
                                  "no longer than {whose}, {most} ft",
    "common_path_unproved": "the longest common path Gordium finds here is {sampled} ft, but sampling can't prove it "
                            "is the longest (a common path can grow faster than you walk toward a place where two "
                            "routes part, then fall to nothing), and {why}",
    "solid_read_only": "measured on the rooms read only ({names} {isnt} read): {reason}",
    "solid_load": "the story's routes are measured round {names}, which {isnt} read and {has} no routes of {its} own. "
                  "Why {it} {isnt} read: {why}",
    "outline_not_read": "the story's outline isn't read: {reason}",
    # paths (one route, or the story's routes)
    "story_not_measured": "the story's routes aren't measured: {reasons}",
    # BCNYS 1003.2 (routes._withhold_ceilings): a room that can't be read or placed is no part, so no row of its own
    "ceiling_rooms_unread": "a room of the model can't be read or placed on a story ({reasons}): its ceiling isn't "
                            "measured, and the means of egress may pass through it, so the ceiling height isn't "
                            "settled here",
    "not_on_floor": "a point measured from isn't on the story's floor (in no room, or in a hole or an obstruction)",
    "no_route": "part of the floor has no route to {exits} (a path 12 in clear of every corner, through door "
                "centres and rooms it may cross)",
    "no_route_host_blocked": "the room {name} has no route to {exits}: it {why}",
    "no_route_via_host": "the room {name} has no route to {exits}: it opens only into {host}, which "
                         "it serves (Gordium's reading, decision 1a), and no route leaves {host} either",
    "route_reenters": "the shortest route found from a point goes back into a 12-in ring it had left (or into "
                      "the room it started in): the route the definition allows is longer, and isn't measured yet",
    "too_many_ties": "more than {most} routes from one point are equally short (within 1e-6 ft): too many to list "
                     "(only a listing asks: every measure reads the tied routes all together, decision 5)",
    "exit_unknown": "no exit on the story has the exit id {exit_id!r}",
    "inside_ring": "a point measured from is within 12 in of a corner: no route is defined from there (decision 2); "
                   "the story's figure covers it by its ring cluster's bound (decision 3)",
    "too_narrow": "part of the floor is shut in: an opening too narrow for NFPA 7.6.1's 12-in clearance from both "
                  "sides",
    "doors_same_centre": "the doors {a} and {b} have the same centre (within 1/16 in): a door listed twice?",
    "door_centre_in_ring": "the door {name}'s centre is within 12 in of a corner other than its jambs: no route through "
                           "it is defined (decision 2)",
    # the most remote point (remote.py)
    "cluster_shut": "the 12-in rings round some corners have no clear edge with a route: the floor there is shut in (an "
                    "opening too narrow for NFPA 7.6.1's 12-in clearance from both sides)",
    "nothing_to_sample": "the story has no clear floor to sample (every room's floor is under obstructions or "
                         "within 12 in of a corner): its travel figure isn't measured",
    # {what} and {advice} from plan_piece_words: the pieces named, each said as what it is (drawn in plan alone, or
    # hung off the floor over open floor), with what the architect can do about it
    "plan_piece_common_path": "a room sampled holds {what}: taken as floor, two ways out may part later, so the "
                              "common path isn't bounded with it either way ({advice})",
    "plan_piece_many": "{name} holds {what}: measured again with each taken as floor, they make {n} cases, more "
                       "than the {most} measured, so its travel figure isn't measured ({advice})",
    "plan_piece_pocket": "part of the floor is reached only through a gap too narrow for the 12-in clearance, and this "
                         "story holds {what}: taken as floor it may open that part onto a longer route, so the travel "
                         "figure isn't measured ({advice})",
    "plan_piece_unbounded": "a room sampled holds {what}, and this figure isn't worked with it taken as floor "
                            "({advice})",
    "plan_piece_faces": "{name} holds pieces that may be floor (drawn in plan alone, or hung over its floor) whose "
                        "overlaps couldn't be told apart, so not every part of them is measured taken as floor: its "
                        "travel figure isn't measured",
    "walk_shut": "a point within 12 in of a corner has no walk on the floor out to its rings' clear "
                 "edge",
    # dead ends and corridor widths (dead_ends.py)
    "corridor_not_legs": "the corridor's centre lines can't be worked out ({why}): its dead ends and width aren't "
                         "measured (decision 6)",
    "corridor_width_stepped": "the corridor's walls step, widen or jog: which of its stretches give its width, rather "
                              "than its alcoves', isn't worked out (decision 6, amended 2026-11-22)",
    "corridor_end_only": "the corridor {name} can't be crossed ({why}, decision 1a): routes along it never count, so "
                         "its dead ends aren't worked out",
    "door_off_legs": "the door {name} isn't on any of the corridor's legs: where it meets the centre line isn't known",
    "exit_door_other_exit": "the door {name} leads straight outside from {room}, an exit's room, but is marked as "
                            "another exit's ({exit}): the drawing and the mark disagree, so the story's exits aren't "
                            "worked out",
    "exits_not_traced": "the stairs or exit passageways {names} on this story aren't traced (their rooms overlapping "
                        "story to story) to an exterior exit door at the level of exit discharge of their own, so they "
                        "may not be exits: how many exits the story has, and how far its routes run to them, isn't "
                        "known (a stair's unmarked door straight outside at its foot is read where flat ground is "
                        "stated)",
    "exits_merge_below": "two of the story's exits are traced to one door out below (they merge before discharge, "
                         "1006.3.3), so which of them are separate exits, and how far apart, isn't worked out",
    "exits_by_area_count": "the story's areas reach different exits ({rooms} reach {n}, through no other room's): "
                           "whether each space reaches enough is a person's check (BCNYS 1006.3.3, all spaces; "
                           "1006.2.1's spaces with one exit), so the story's exit count isn't worked out",
    "exits_end_room_unknown": "{rooms}: rooms holding an exit door beside the story's corridors, or between two of "
                              "its areas, whether a route may cross them not stated (pass_through, lockable or use): "
                              "which exits the story's areas reach isn't known",
    "exits_by_area": "the story's areas reach different exits (a room with a door out of its own opening inside only "
                     "into an exit, two tenants sharing a stair): how far apart each area's exits are isn't worked "
                     "out",
    "exits_joined": "the exit rooms {names} are joined to another (one exit), which the common path's and the dead "
                    "ends' pairs of exits don't read yet: they aren't worked out",
    "dead_end_unbounded": "from one of its closed ends no point of the corridors has routes along them to two "
                          "distinct exits (a way out through a room off them, a lobby say, never counts along "
                          "them): where its dead end ends isn't defined",
    "dead_end_open_room": "the corridor {via} opens onto {name} with no wall or door between (a room separation "
                          "line) where a dead end runs: how far the dead end reaches through that room isn't "
                          "worked out, so its length isn't known (a wall or door drawn there, if there is one, lets "
                          "it be measured)",
    # the common path through a dead end (common_path.py, decision 5 amended 2026-11-29)
    "common_path_dead_ends_unknown": "the routes to two exits from a point both go on along {name}, whose dead ends "
                                     "aren't worked out ({why}): whether they are still in one dead end, and so not "
                                     "yet two separate ways out, isn't known",
    # remoteness and the diagonal (straight.py)
    "space_ratio_open": "the room {name} opens into another without a door (a passage: a room separation line or an "
                        "opening drawn as a gap), so the space its exit access doorways serve runs on beyond it: how "
                        "far apart they are against its diagonal (BCNYS 1007.1.1) isn't worked out",
    "space_ratio_readings": "the exit access doorways of {name} may also serve the rooms behind it or beyond its "
                            "doorways, whose people may pass through it ({rooms}), so how far apart they are "
                            "against the diagonal (BCNYS 1007.1.1: \"the area to be served\") is worked both ways: "
                            "it passes only if the doorways are far enough apart even counting those rooms, and fails "
                            "only if they are too close for the room on its own",
    "space_ratio_unread": "a room whose way out may pass through {name} isn't read, so the area its exit access "
                          "doorways serve, and its diagonal (BCNYS 1007.1.1), aren't known",
    "space_ratio_no_diagonal": "the room {name}'s outline has no length across, so its diagonal (BCNYS 1007.1.1) "
                               "isn't measured",
    "too_few_exits": "the story has {count} distinct exit(s) (counted by the exit each exit door leads into): "
                     "remoteness needs two",
    "outline_needed": "the story's outline isn't read, so its diagonal and areas aren't measured: {reason}",
    "outline_short": "the story's outer or inner outline doesn't hold all of it (outside it: {names}), so its diagonal, "
                     "and how far apart its exits are against it, aren't measured",
    "outline_not_outer": "the story's outer outline isn't at least {wall} in outside its inner one along every wall (drawn at the "
                         "walls' inside faces?), so its diagonal, and how far apart its exits are against it, aren't "
                         "measured",
    # the parts handed to the rules (__init__.py)
    "stated_not_given": "stated by the architect ({what}), and Gordium has no mark for it in the model yet",
    # a corridor's fact the architect states on its room (CORRIDOR_STATED): left out, or not of its kind
    "corridor_fact_not_stated": "not stated for this corridor: {what} (the room's {mark} mark)",
    "corridor_fact_not_read": "{what} is given as {got}, not {kind}",
    "not_measured_yet": "Gordium doesn't measure this yet",
    "readings": "given as two readings for open question {question} of the route note ({words}): a rule reading it "
                "complies only if it complies under both, fails only if it fails under both, else needs review",
    "readings_both": "given as four readings, for open questions 7 and 13 of the route note ({words}): a rule reading "
                     "it complies only if it complies under every one, fails only if it fails under every one, else "
                     "needs review",
    "room_not_measured": "the room {name} isn't read: {reason}",
    # a room's floor area (_floor_area: the occupant load's area, BCNYS 1004.5), measured whether or not its story's
    # routes are; the host's outline at the finished wall faces, never a guess
    "area_off_plan": "the room {name} isn't on the plan where it can be read (not enclosed, redundant or not placed), "
                     "so its floor area isn't measured",
    "area_no_outline": "the room {name} gives no outline its floor area can be measured from (in Revit: a boundary with a "
                       "curved segment, one that isn't a single simple outline, or none), so its floor area isn't "
                       "measured",
    "area_not_read": "the room {name}'s floor area isn't measured: {reason}",
    "maybe_kind": "the enclosed space {name} has no room drawn in it: it may be a {kind}",
    "maybe_kind_story": "{n} enclosed areas on {name} have no Room drawn in them{sizes}: any may be a {kind} (place a "
                        "Room in each, or tick the level Gordium: No rooms on this level if it holds no rooms; each is "
                        "listed with its place in Mark for egress)",
    # rooms the model has, or may have, that aren't read (routes.unread_parts): every rule over the building's spaces
    # or corridors needs review with these words, never "not applicable" for want of a space (no_rooms_needs_review)
    "story_no_rooms": "no indoor room is drawn on {name}",
    "unread_model": "no room is read from this model ({reason}), so its spaces and corridors aren't known",
    "unread_story": "no indoor room is drawn on {name}, so its spaces and corridors aren't known (draw its rooms, or mark its level Gordium: No rooms on this level)",
    "unread_room": "the room {name} isn't on any story read ({reason}), so it isn't checked",
    "unread_off_plan": "the room {name} isn't on the plan where it can be read (not enclosed, redundant or not placed), "
                       "so it isn't checked",
    # the rooms a space's routes pass through (intervening.py: 1016.2)
    "passed_unread": "the room {name} isn't read, so the rooms its egress passes through aren't known",
    "passed_no_exit_access": "no route from {name} reaches an exit without crossing a room a route may not cross, so the "
                             "rooms its egress passes through aren't known",
    "passed_served_through": "{name}'s egress runs through {room}, the room it serves (Gordium's reading): the rooms it "
                             "passes through are that room's, not measured here",
    "passed_door_elsewhere": "{door} of {name} opens into {room}, through which no route reaches an exit: its egress "
                             "may also run that way, so the rooms it passes through aren't known",
    "passed_exit_unclear": "the door {door}, on {name}'s way out, is marked an exit but isn't where its kind says (an "
                           "exit entered as a room that is neither side of it, or an exterior exit with no outside "
                           "side), so its way out isn't known",
    "passed_exit_behind": "an exit is reached from {name}'s way out only through {room}, a room no route crosses (a "
                          "store room, a kitchen, a room that can be locked): the rooms its egress passes through "
                          "aren't known",
    "passed_function_on_the_way": "a room on {name}'s way out states the function of a kitchen, store room or bedroom "
                                  "({rooms}): which it is isn't known",
    "passed_function_unknown": "a room on {name}'s way out states a function that is none of Table 1004.5's rows as "
                               "written ({rooms}): whether it is a kitchen, store room or bedroom isn't known (state "
                               "its function as one of the list's words)",
    "passed_unit_inside": "{name} may be a dwelling or sleeping unit drawn as one room (its function is residential, "
                          "dormitory or institutional sleeping, or isn't stated as one that is no dwelling's): its "
                          "bedrooms, bathrooms and closets aren't drawn, so what its egress passes through isn't known",
    "passed_passage_elsewhere": "{name} is joined with no door to a room through which no route reaches an exit: its "
                                "egress may also run that way, so the rooms it passes through aren't known",
    "passed_lobby": "{name}'s egress may pass through the lobby {lobbies}: whether it is an elevator lobby whose exit "
                    "access door is electrically locked (1016.2 item 4) isn't read",
    "exit_access_unclear": "the room {name} is joined by passages to other rooms a route may cross: which of its doors "
                           "lead out without coming back into it isn't worked out",
    "passage_in_ring": "the passage from the room {name} has its middle within 12 in of a corner: whether a route "
                       "leaves by it isn't worked out",
    "no_room_doors": "the story has no room besides its corridors: no room door to measure from",
    "no_exit_access": "the room {name} has no door from which a route reaches an exit without coming back into it",
    "exit_side_unclear": "the room {name} is beside the exit door {door}, whose exit ({exit_id!r}) is neither room it "
                         "joins: whether the room is the exit (a stair enclosure) or a space it serves isn't known",
    # areas (areas.py)
    "area_room_not_read": "the room {name} isn't read, so what it adds to the story's areas isn't known",
    "area_no_rooms": "no indoor room is drawn on {name}, so the areas its rooms count in aren't known",
    "area_main_occupancy_unknown": "the room {name} may be an accessory occupancy (508.2), and which occupancy is the "
                                   "building's main one isn't settled by its stated groups (Gordium reads it for Groups R, "
                                   "I-4 and E only, and only where one group is stated), "
                                   "so the story's accessory area isn't known",
    "area_accessory_maybe": "the room {name} has no Gordium: Function of the building's main occupancy ({main}), so it may "
                            "be an accessory occupancy (508.2) besides the storage rooms: the story's accessory area "
                            "isn't known",
    "area_day_care_not_main": "the room {name} is marked {use}, and day care isn't the building's main "
                              "occupancy ({main}), so it may be an accessory occupancy (508.2) besides the storage "
                              "rooms: the story's accessory area isn't known",
    "area_not_occupied_function": "the room {name} is marked Gordium: Not occupied but Gordium: Function {function}: "
                                  "a room nobody occupies isn't used for storage or anything else, so the two marks "
                                  "disagree, and whether it is an accessory occupancy (508.2) turns on which is right: "
                                  "the story's accessory area isn't known",
    "area_not_occupied_use": "the room {name} is marked Gordium: Not occupied but {use}: a room nobody "
                             "occupies isn't used as one, so the two marks disagree, and whether it is an accessory "
                             "occupancy (508.2) turns on which is right: the story's accessory area isn't known",
    "area_exit_function": "the room {name} is an exit (a stair enclosure or an exit passageway, used for nothing but "
                          "egress, 1023.1, 1024.1) but is marked Gordium: Function {function}: the two disagree, and whether "
                          "it is an accessory occupancy (508.2) turns on which is right: the story's accessory area "
                          "isn't known",
    "area_exit_use": "the room {name} is an exit (a stair enclosure or an exit passageway, used for nothing but egress, "
                     "1023.1, 1024.1) but is marked {use}: the two disagree, and whether it is an "
                     "accessory occupancy (508.2) turns on which is right: the story's accessory area isn't known",
    "area_unwalled_covered": "whether the building has covered areas with no walls (a carport, or parking under the floor "
                             "above, open on a side) isn't stated as No (Gordium: Covered areas without walls): such an "
                             "area lies outside {name}'s exterior walls, so no room shows it, and it may be an "
                             "accessory occupancy (508.2): the story's accessory area isn't known",
    "area_use_function_contradict": "the room {name} is marked Gordium: Use {use} but Gordium: Function {function}: "
                                    "whether it is an accessory occupancy (508.2) turns on which is right, so the "
                                    "story's accessory area isn't known",
    "area_mechanical_maybe_storage": "the room {name} is marked Gordium: Use Other beside Gordium: Function Accessory "
                                     "storage or mechanical equipment room: it may be a storeroom, an accessory "
                                     "occupancy (508.2), so the story's accessory area isn't known (Gordium: Use "
                                     "Workroom says a mechanical room; Gordium: Use Accessory storage counts it)",
    "area_not_covered": "{sf} sq ft of {name} inside its exterior walls is in no room (an open area, such as parking "
                        "under the building, may be an accessory occupancy no room shows): the story's accessory area "
                        "isn't known",
    "net_area_bounds": "given as its least and its most (none: no room's outline proves how much of it is occupied, a "
                       "room may hold a closet, a toilet or a mechanical space; {high} sf, every area that may be "
                       "occupied, the floor in no room included): 202 FLOOR AREA, NET leaves out corridors, stairways, "
                       "ramps, toilet rooms, mechanical rooms and closets: a rule reading it complies only if it complies "
                       "at both, fails only if it fails at both",
    "area_no_use": "the room {name} has no use given: which of the story's areas it counts in isn't known",
    # a room's use read from its function (room_use.py): where a corridor or a lobby, which no function rules out,
    # could make a figure kinder, the figure waits on the mark, its reason naming the reading
    "corridor_use_read": "the room {name} may be a corridor: no use is marked on it, and a use read from its Function "
                         "doesn't rule one out. {reading}",
    "area_use_read_mechanical": "the room {name} has no use marked on it, and its Function, Accessory storage or "
                                "mechanical equipment room, doesn't say whether it is a storeroom or a mechanical "
                                "room: whether it counts in the story's storage area isn't known (mark a storeroom's "
                                "Gordium: Use Accessory storage, a mechanical room's Workroom). {reading}",
    "pass_through_function_differ": "the room {name} is marked Gordium: Pass through Yes, but its Gordium: Function, "
                                    "{function}, names a storeroom or a mechanical room, and no exit route passes "
                                    "through a storage room (BCNYS 1016.2 item 6): a person checks whether a route may "
                                    "cross it (or correct the marks)",
    "use_function_differ": "the room {name} is marked Gordium: Use {use} beside Gordium: Function {function}, a room "
                           "whose use is {read}: the two disagree, so Gordium reads the room by its Use as marked and a "
                           "person checks which is right (or correct one of the two marks)",
    "area_unknown_space": "the story has an enclosed space with no room drawn in it ({name}): which area it counts in "
                          "isn't known",
    "area_rooms_overlap": "the rooms {a} and {b} overlap: an area counted twice",
    # where each story sits against the grade plane (story_place.py)
    "no_ground": "no ground is stated (flat ground, or spot grades at the walls): where the grade plane is, and so "
                 "which story is above or below it, isn't known",
    "ground_existing": "the ground given is the existing ground, not the finished ground the grade plane is "
                       "measured from (the Building Code's grade plane, 202)",
    # spot grades taken as the existing ground (Rhino's unticked spot ground, Revit's No: the same facts), naming each host's own
    # control quoted whole, as the zoning stop's (model_measurement/stops.py existing_spots; GOD-218 round 6)
    "ground_existing_spots": "the spot grades are taken as the existing ground, not the finished ground the grade "
                             "plane is measured from (the Building Code's grade plane, 202), so which story is above "
                             "or below the grade plane isn't known. Where nothing will be regraded near the building, "
                             "say so: in Rhino, tick \"No regrading near the house\"; in Revit, answer \"Spot grades are "
                             "the finished ground (no regrading near the house)\" Yes in Project details (the mark "
                             "\"Gordium: Spot grades are finished ground\"). Else set the finished ground (in Rhino, "
                             "click \"I'll regrade: set finished ground…\"; in Revit, choose \"Finished spot "
                             "grades\" and place them: \"Place finished spot grades\")",
    "ground_assumed": "the ground is assumed flat, not stated ({why}): where the grade plane is isn't known",
    # the words follow where the ground came from, as the zoning stop's (model_measurement/stops.py,
    # spots_not_finished, ground_not_stated_finished): Revit's plain spot grades, or terrain / a source not said
    "ground_spots_not_finished": "the spot grades aren't stated as the finished ground the grade plane is measured "
                                 "from: Gordium can't tell these spot grades are the finished ground, so which story "
                                 "is above or below the grade plane isn't known. In Project details, answer "
                                 "\"Spot grades are the finished ground (no regrading near the house)\" Yes (the mark "
                                 "\"Gordium: Spot grades are finished ground\"), or choose \"Finished spot grades\" "
                                 "and place them",
    "ground_given_not_finished": "the ground given isn't stated as the finished ground the grade plane is measured "
                                 "from: Gordium can't tell this ground is the finished ground, so which story is above "
                                 "or below the grade plane isn't known",
    "ground_disagrees": "the ground is stated flat at {flat} but finished ground at an opening is stated higher "
                        "({high}): which is right isn't known",
    "ground_disagrees_spots": "the highest finished spot grade is {high} but finished ground at an opening is "
                              "stated higher ({stated}): the spots don't bound the grade plane",
    "ground_openings_not_read": "the finished ground stated at an opening or an area well's floor can't be read",
    "ground_spots_not_read": "the spot grades can't be read (each is a point with an elevation)",
    "ground_no_outline": "the stories' outlines aren't all given, so which spot grades are at the building's walls "
                         "isn't known",
    "ground_wall_bare": "{count} wall(s) of the building have no spot grade within 2 ft: the ground there, and so the "
                        "grade plane, isn't known",
    "levels_ground_bare": "{count} wall(s) of the building lack a spot grade within 2 ft outside each end: the "
                          "lowest and highest ground around the building aren't known",
    "place_no_rooms": "no story has rooms with a floor elevation",
    "place_description": "the model isn't read whole ({reasons}): a story may be missing",
    "place_levels_not_all": "the model doesn't list every one of its levels (one with nothing drawn on it, an open "
                            "parking story, may be a story): which story is the first above grade plane isn't known",
    "place_story_no_rooms": "the level {name} has no rooms: it isn't placed as a story",
    "place_floor_not_read": "the floor elevation of the room {name} isn't read: {reason}",
    "place_level_not_read": "the elevation of the level {name} isn't read",
    "place_levels_disagree": "the model gives the level {name} two heights (its levels and its list of every level "
                             "disagree): which is right isn't known",
    "place_under_lowest": "the lowest level is {gap} above the lowest ground stated: a story with no level of its own "
                          "(an undercroft drawn from the level above) may stand under it",
    "place_story_spread": "the rooms of {name} have floors {spread} apart: they may be two stories (a room drawn on a "
                          "lower level with an offset)",
    "place_level_inside_story": "the level {name} lies within a story's floors: a story may be drawn on another level",
    "place_split_level": "the floors of {a} and {b} overlap in height (a split level): which story is above which "
                         "isn't clear",
    "place_either": "{name} could be {could}, depending on where the grade plane lies within what the ground stated "
                    "allows",
    "place_either_levels": "{name} could be {could}, depending on where the grade plane lies within what the ground "
                           "stated allows and on whether the levels {levels} are stories (a level with no rooms drawn, "
                           "or a small one that may be a mezzanine)",
    "place_not_a_story_not_read": "the level {name}'s not-a-story mark is {got}, not yes or no: whether it is a "
                                  "story isn't known",
    "place_not_a_story_has_rooms": "the level {name} is marked not a story, yet rooms, or an enclosed space with no "
                                   "room drawn in it, are on it: which is right isn't known",
    "place_too_many_levels": "{count} levels have no rooms: whether each is a story nobody drew rooms on is tried both "
                             "ways only up to 8",
    # the building's levels (story_place.building: the most stories it can have, nothing below its exit discharge)
    "levels_fewer_than_stated": "the model has {count} level(s) that may be stories, but {said}: the model may not "
                                "hold every floor",
    "levels_stair_not_read": "flight {n} of the stairs can't be read (its foot or its nosings' heights), so whether it "
                             "goes below the lowest level or above the highest isn't known",
    "levels_stair_below": "a flight of stairs goes down below {lowest}, the lowest level: a floor with no level of its "
                          "own may be down there",
    "levels_stair_above": "a flight of stairs goes up above {highest}, the highest level: a floor with no level of its "
                          "own may be up there",
    "levels_lowest_no_rooms": "the lowest level, {name}, has no rooms drawn: it may be a story nobody drew rooms on, "
                              "below the others",
    "levels_room_below": "a room on {name} has its floor below the lowest level (a sunken room, or a lower floor "
                         "drawn from this level): something lies below the lowest story",
    "levels_doors_not_read": "the model's doors aren't read, so whether a door leads outside from an upper story "
                             "isn't known",
    "levels_door_not_read": "the door {name} isn't read (its level, or the two sides it joins: each the outside or a "
                            "room of the model): whether it leads outside, and from which story, isn't known",
    "levels_door_outside_above": "the door {name} leads outside from {level}, above the lowest story: that story may "
                                 "be a level of exit discharge too (a hillside) or the door a balcony's, so the "
                                 "stories below it can't be ruled out",
    "levels_door_room_raised": "the door {name} leads outside from a room whose floor isn't at the lowest level's "
                               "height (a raised or sunken entry, or a floor not given): the level of exit discharge "
                               "may be between two stories",
    "levels_passage_outside": "an opening with no door joins a room to the outside: which story it leaves from isn't "
                              "read",
    "levels_no_door_outside": "no door leads outside from the model: its level of exit discharge isn't known",
    "levels_under_ground": "the highest level is {gap} below the highest ground stated: stories with no level of "
                           "their own may stand above it (the model may hold only a basement)",
    "levels_stairs_not_read": "a stair, ramp or ladder may be anywhere (the stairs aren't read, or none is drawn "
                              "beside two or more levels, or the ramps, alternating tread devices or ship's ladders "
                              "aren't said none), so whether one goes below the lowest level or above the highest "
                              "isn't known",
    "levels_door_raised": "the door {name} leads outside, but its bottom isn't at the lowest level's floor (a split "
                          "entry between two stories), or isn't read: the level of exit discharge may be between two "
                          "stories",
    "levels_stories_unread": "a story count given for the building can't be read (not a number): the model may not "
                             "hold every floor",
    "levels_lowest_under_ground": "the lowest level is {gap} below the highest ground stated (a basement): the stories "
                                  "above grade plane can't be told from the levels, and its door out may be an "
                                  "areaway's",
    "levels_upper_at_ground": "{name} is within 6 ft of the highest ground stated (a hillside): it may open onto the "
                              "ground, a level of exit discharge above the lowest, so the stories below it can't be "
                              "ruled out",
    "levels_intermediate": "the model has {n} levels that may be stories: one may have stories both above and below "
                           "it",
    "ground_buildings_apart":"the stories' outlines come apart in {count} pieces (separate buildings?): which spot "
                              "grades are each building's ground isn't known",
    # whether the story's rooms exit directly outside (BCNYS 1006.3.4 item 2: __init__.rooms_exit_outside)
    "outside_no_rooms": "the story has no room besides its exits",
    "outside_way_unclear": "the space of {name} has no door to the outside and opens into no corridor or lobby: "
                           "whether it exits directly outside isn't known",
    "outside_hall_unclear": "the space of {name} reaches the outside through a corridor or lobby that may be its own "
                            "(a hallway within one dwelling or tenant space): whether it exits directly outside isn't "
                            "known",
    "outside_into_exit": "the space of {name} has a way out besides the shared corridor ({door}): whether it exits "
                         "directly outside isn't known",
    "outside_stair": "the space of {name} may have a stair, ramp or ladder within it besides the shared corridor (to "
                     "another story, maybe to its own door out): whether it exits directly outside isn't known. " +
                     STAIRS_TO_DO,
    "outside_link_elsewhere": "a door or opening of the room {name} isn't read on this story (drawn on another "
                              "level, or listed only among the openings?): whether it exits directly outside isn't "
                              "known",
    "outside_link_unread": "a door or opening the model gives can't be read (which rooms it joins): whether each space "
                           "exits directly outside isn't known",
    "outside_door_not_marked": "the space of {name} has a door to the outside ({door}) not marked as an exit door at "
                               "the level of exit discharge: whether it is one isn't known (exits are marked, never "
                               "guessed)",
    # the dwelling units on a story (Table 1006.3.4(1): dwelling_units.py)
    "units_use_unknown": "the room {name} has no use given: whether it is a corridor (shared) or part of a dwelling "
                         "unit isn't known",
    "units_use_read": "the room {name} has no use marked on it: a use read from its Function doesn't rule out a "
                      "corridor or lobby shared between dwelling units, so whether it is shared or part of a dwelling "
                      "unit isn't known. {reading}",
    "units_function_unknown": "a room of the space of {name} states no function, or one that doesn't settle it (not "
                              "on Table 1004.5's list, or a sleeping use; Revit's room mark for it): whether it is a "
                              "dwelling unit, or a room shared between units, isn't known",
    "units_stair": "the space of {name} may have a stair, ramp or ladder within it: it may hold the upper part of a "
                   "dwelling unit whose door is downstairs. " + STAIRS_TO_DO,
    "units_link_elsewhere": "a door or opening of the room {name} isn't read on this story (drawn on another level, "
                            "or listed only among the openings?): it may be a dwelling unit's own way out, so the "
                            "units aren't counted",
    "units_link_unread": "a door or opening the model gives can't be read (which rooms it joins): it may be a dwelling "
                         "unit's own way out, so the units aren't counted",
    "units_exit_function": "the room {name} is taken as an exit, yet states a function (an exit has none: a unit's "
                           "door marked an exit?): it may be a dwelling unit, so the units aren't counted",
    "units_hall_residential": "the room {name}, marked a corridor or lobby, states a function a dwelling unit may "
                              "have and opens into no room of a dwelling unit (only into halls, exits, the outside, or "
                              "toilets, closets or rooms of another use): it may be a dwelling unit marked a hall, so "
                              "the units aren't counted",
    "units_shared_room": "the room {room} (a closet, toilet or storeroom, or a room not itself residential) opens onto "
                         "two or more rooms of the space of {name}: it may be shared by two dwelling units",
    "units_no_entrance": "the space of {name} has no door or opening to a corridor, an exit or the outside: it may be "
                         "part of a dwelling unit on two stories, which story counts it isn't known",
    "units_entrances": "the space of {name} has {count} ways out to the corridors, exits or outside ({doors}): it "
                       "may be two dwelling units joined by a door",
    # the count from the architect's unit marks (Gordium: Unit, rooms[].unit: dwelling_units._marked)
    "units_mark_unreadable": "the room {name}'s unit mark is {got}, not a unit's name: which dwelling unit it belongs "
                             "to isn't known",
    "units_mark_several": "the room {name}'s unit mark names more than one unit ({got!r}): a room belongs to one "
                          "dwelling unit, so the units aren't counted",
    "units_mark_alike": "the unit marks {names} differ only in capitals or in where spaces stand: one dwelling unit or "
                        "two isn't known",
    "units_mark_apart": "the rooms marked unit {unit!r} come apart on this story ({rooms} not joined to the rest "
                        "through its own rooms): two dwelling units given one name, or a room of it left unmarked "
                        "(mark the rooms between them too)",
    "units_mark_not_dwelling": "every lived-in room marked unit {unit!r} states a function no dwelling unit is made of "
                               "(a listed other use): whether it is a dwelling unit isn't known",
    "units_mark_on_exit": "the room {name} is taken as an exit (a stair enclosure or exit passageway, shared) yet is "
                          "marked unit {unit!r}: which is right isn't known",
    "units_mark_hall_function": "the room {name}, marked a corridor or lobby with no unit mark, states a function a "
                                "dwelling unit may have and opens into rooms of fewer than two named units: it may be "
                                "a unit's room left unmarked (mark its unit if it is one); a lobby shared by units "
                                "reached only through other halls can't be told from one, so the units aren't "
                                "counted",
    "units_mark_left_out": "the room {name} has no unit mark while other rooms of this story have one, and may be a "
                           "dwelling unit's room (it states a function a dwelling unit may have, or none): mark its "
                           "unit, or, if it is shared between units, mark its use Corridor or Lobby",
    # each door's own part (doors.py, section group 6a): its sizes only from the maker's stated clear opening
    "door_no_stated_clear": "the door {name} has no maker's stated clear opening (its type's clear width and height, "
                            "confirmed): its size is never taken from the door's own size or its leaf",
    "door_clear_not_read": "the door {name}'s clear opening isn't read: {reason}",
    "door_clear_disagree": "the door {name}'s {where} gives a clear {size} of {other} in and its maker's stated "
                           "clear opening {stated} in: which is the door's isn't clear",
    "door_leaves_not_given": "the door {name} doesn't say how many leaves it has (one; or a pair with no mullion, or a "
                             "mullioned pair whose clear width isn't the narrower leaf's: two), and the model doesn't give it (a door "
                             "type's leaves mark)",
    "door_leaves_not_read": "the door {name} gives its leaves as {got}, not 1 or 2",
    "door_exit_kind_not_read": "the door {name} gives its kind of exit as {got}, not one Gordium reads",
    "door_sides_not_read": "the door {name}'s sides (the two rooms, or a room and outside, it joins) aren't read",
    "door_side_no_use": "a side of the door {name} is the room {room}, which has no use given: whether it is a "
                        "corridor isn't known",
    "door_side_use_not_read": "a side of the door {name} is the room {room}, whose use is given as {got!r}, none of "
                              "the listed uses as written: whether it is a corridor isn't known",
    "door_sides_no_use": "neither side of the door {name} has a use marked ({a} and {b}), so whether either is a "
                         "corridor isn't known: {each}",
    "door_side_use_read": "a side of the door {name} is the room {room}, which has no use marked on it: a use read "
                          "from its Function doesn't rule a corridor out, so whether it is one isn't known. {reading}",
    "egress_side_unclear": "which way egress travel goes through the door {name} isn't worked out: travel may cross it "
                           "both ways (two rooms that both lead out through it, a room others' routes cross, an exit "
                           "stair that may discharge through it, an outdoor area whose way out is back inside)",
    "door_swing_not_given": "the door {name} doesn't say which side it swings into (in Revit, read from the swing arc "
                            "its plan symbol draws, where that settles it)",
    "door_swing_not_read": "the door {name} says it swings into {got}, not one of the two sides it joins",
    "door_not_on_routes": "the door {name} isn't one the routes read (its story's routes need review, or it isn't "
                          "placed): which way egress travel goes through it isn't known",
    # the occupant load a door serves (routes/serves.py; design_checker/occupant_load.py adds the rooms' loads)
    "door_load_not_on_routes": "the door {name} isn't one the routes read (its story's routes need review, or it "
                               "isn't placed): whose egress passes through it isn't known",
    "door_load_rooms_unread": "a room on the story isn't read ({names}): whose egress passes through each door isn't "
                              "known",
    "door_load_unknown_space": "the story has an enclosed space with no room drawn in it ({names}): what it holds and "
                               "which doors its occupants pass isn't known",
    "passed_no_way_out": "the room {name} has no way out at all on its story: whose egress passes through it isn't known",
    "door_load_no_way_out": "the door {name} joins rooms with no way out at all ({names}): whose egress passes through "
                            "it isn't known",
    "door_load_other_levels": "another story's occupants may pass through the door {name}: it is on the path from "
                              "where they arrive ({rooms}: a stair stands or may stand there, or an exit stair discharges through "
                              "it) to an exit or its discharge (1004.2.3, 1005.4, 1005.6, 1028.2), so its story's rooms "
                              "alone don't give its occupant load",
    "door_load_other_levels_unplaced": "another story's occupants may pass through the door {name}: {ways} isn't ruled "
                                       "out, and any of them may stand in a room whose way out passes it ({rooms}), so its story's "
                                       "rooms alone don't give its occupant load (1004.2.3, 1005.6): where the "
                                       "building has none, the tick named says so",
    "door_load_from_levels": "; they may come from {levels}",
    "door_operation_not_given": "the door {name} doesn't say how it operates (side-hinged, sliding, folding, pocket)",
    "door_operation_other": "the door {name}'s operation is given as other: whether it is a pivoted or balanced door "
                            "(swinging) or another kind isn't known",
    "door_side_room_not_read": "a side of the door {name} is the room {room}, which isn't read: its floor area isn't "
                               "known",
    # section group 6e (1010.2.8): what latches or locks each door
    "door_hardware_not_given": "the door {name} doesn't say what latches or locks it (panic or fire exit hardware, "
                               "with or without an electric lock it releases, another latch or lock, or none), and "
                               "the model doesn't give it (a door's hardware mark)",
    "door_hardware_not_read": "the door {name} gives its hardware as {got}, not panic, panic_electric, latch or none "
                              "(a door's hardware mark)",
    "door_electric_lock_not_asked": "the door {name} is latched by something other than panic hardware: whether it "
                                    "is electrically locked isn't asked",
    # the building facts' marks, PR D: fire ratings as the architect types them into Revit's Fire Rating parameter
    "door_fire_rating_not_given": "the door {name}'s type gives no Fire Rating (in Revit, the door type's Fire Rating "
                                  "parameter)",
    "door_fire_rating_not_read": "the door {name}'s type gives its Fire Rating as {got}, not a duration Gordium reads "
                                 "(such as 20 min, 60 min, 1 hr, 1-1/2 hr)",
    "enclosure_rating_not_given": "the walls bounding {name} aren't given with their Fire Ratings",
    "enclosure_rating_gap": "a piece of the boundary of {name} isn't a wall of this model with a Fire Rating Gordium "
                            "reads (a room separation line, a curtain wall, a wall in a linked model, a wall stopping "
                            "below the floor above, or a wall type whose Fire Rating is blank or isn't a duration): "
                            "{got}",
    "enclosure_not_an_exit": "{name} isn't an exit stair enclosure or exit passageway: its walls' rating isn't asked",
    "door_side_exit_unknown": "whether a side of the door {name}, {room}, is an exit enclosure isn't worked out",
    "door_side_rating_unknown": "the rating of the {what} on a side of the door {name}, {room}, isn't known: {reason}",
    "door_side_other_story": "a side of the door {name}, {room}, is read on another story than the door: whether the "
                             "door is in its enclosure's wall there isn't known",
    "exit_passageway_marked_corridor": "{name} is marked a corridor and is entered as an exit (through a door marked an "
                                       "exit enclosure or exit passageway): whether it is a corridor or an exit's "
                                       "enclosure (whose walls 1023.2 and 1024.3 rate) isn't settled, so a person checks "
                                       "it as each",
    "door_required_rating_unread": "the rating Table 716.1(2) asks of the door {name} isn't read yet (the wall it is "
                                   "in may be an exit enclosure's, a corridor's, a shaft's, a fire barrier's or a fire "
                                   "wall's, up to 3 hours): its own rating never passes it yet",
    "enclosure_walls_unchecked": "whether the walls given for {name} are every wall round it on its story, from its "
                                 "floor to the floor above, isn't proved yet: its walls' ratings never pass it",
    "enclosure_rating_short": "fewer Fire Ratings are given for the walls of {name} than its outline has sides: a piece "
                              "of its boundary isn't given at all",
    "stairs_not_placed": "where the flights of stairs stand isn't worked out, so whether {name} holds one isn't known",
    "enclosure_unmarked_stair": "{name} holds a flight of stairs, but no door marked an exit enclosure or exit passageway "
                                "enters it on this story (the stair's discharge story, or a story it passes): its "
                                "walls' Fire Ratings aren't read there",
    "stair_in_corridor": "{name} is marked a corridor, but a flight of stairs stands in it (a stair hall, or a stair "
                         "open to it): whether it is a stair's enclosure (whose walls 1023.2 rates) isn't settled, so a "
                         "person checks it as one",
    "door_horizontal_exit": "the door {name} is marked a horizontal exit: its wall is a fire barrier (1026.2), not a "
                            "corridor's",
    "door_between_corridors": "both sides of the door {name} are corridors (a door across a corridor, or a horizontal "
                              "exit): it isn't in a corridor's wall, so which rating it needs isn't known",
    "door_between_exits": "both sides of the door {name} are exits (a stair and an exit passageway, say): 1023.3.1 may "
                          "make them one enclosure with no separation between, so whether the door is in an "
                          "enclosure's wall isn't known",
    "door_side_may_be_shaft": "a side of the door {name}, {room}, may be a shaft or a stairway's enclosure (it holds a "
                              "flight of stairs not marked an exit, or is stated not occupied, or where the stairs stand "
                              "isn't worked out): whether the door is in such a wall isn't known",
    "door_wall_rating_not_given": "the wall the door {name} is in gives no Fire Rating Gordium reads (in Revit, its wall "
                                  "type's Fire Rating parameter: blank, a curtain wall, or a door not hosted in a wall of "
                                  "this model)",
    "door_wall_rating_not_read": "the wall the door {name} is in gives its Fire Rating as {got}, not a duration Gordium "
                                 "reads (such as 1 hr, 2 hr, 120 min)",
}


# how floor.py names each piece that may be floor a person stands on (a room's plan_pieces), and so how it is said
DRAWN = " drawn in plan alone"
HUNG = " hung over its floor"


def plan_piece_words(rooms, ids=None, plural=False) -> dict:
    """The blanks {what} and {advice} of a plan_piece stop, from the pieces of these rooms (only those whose id() is in
    `ids`, when given), each named (the first three, then how many more: the live eval, a fixed example named things
    the room didn't hold): a piece drawn in plan alone may be a rug (draw it in 3D); one hung off the floor over open
    floor (floor with nothing reaching the floor under it) has floor a person may stand on under it, which the model
    shows, so nothing needs redrawing."""
    names = [n for r in rooms if r is not None for n, p in (getattr(r, "plan_pieces", None) or [])
             if ids is None or id(p) in ids]

    def listed(suffix_is_hung):
        got = list(dict.fromkeys(n[: -len(HUNG)] if n.endswith(HUNG) else n[: -len(DRAWN)] if n.endswith(DRAWN) else n
                                 for n in names if n.endswith(HUNG) == suffix_is_hung))
        if len(got) > 3:
            return ", ".join(got[:3]) + f" and {len(got) - 3} more"
        return " and ".join([", ".join(got[:-1]), got[-1]]) if len(got) > 1 else (got[0] if got else "")

    hung_names, drawn_names = listed(True), listed(False)
    hung, drawn = bool(hung_names), bool(drawn_names) or not names
    many_d = plural or len({n for n in names if not n.endswith(HUNG)}) > 1
    d = (f"{drawn_names or 'a fixture'}, drawn in plan alone, which may be floor a person stands on (a rug, a curbless "
         "shower)")
    h = (f"{hung_names}, hung off the floor over open floor, which a person may stand under")
    them = "them" if many_d else "it"
    hung_advice = "nothing needs redrawing; where one does reach the floor, model it reaching the floor"
    if hung and drawn:
        return {"what": f"{d}, and {h}", "advice": f"draw those drawn in plan alone in 3D; for those hung, {hung_advice}"}
    if hung:
        return {"what": h, "advice": hung_advice}
    return {"what": d, "advice": f"draw {them} in 3D"}


class Stop(Exception):
    """A route measurement that gets no value, with its reason from the table (every blank shown as the interior's
    reasons show it: interior.stops.said)."""

    def __init__(self, which: str, /, **blanks):
        from model_measurement.interior.stops import said
        self.key = which
        self.reason = STOPS[which].format(**{k: said(v) for k, v in blanks.items()})
        super().__init__(self.reason)
