"""What the model shows none of, as readings to confirm (model_measurement/interior/none_readings.py, GOD-97): offered
only where nothing is claimed and everything the model gives agrees; never a claim (the rules read only `has_none`).
Synthetic descriptions, the shapes a real model gives (no client model in the repository). Each test fails when its
part of the reading is taken out."""

import copy

from model_measurement.interior import has_none
from model_measurement.interior.none_readings import (ATD_LEAST_DEGREES, BUILDING_KINDS, KINDS, RISER_MOST, TREAD_LEAST,
                                                      WALKING_SLOPE_MOST, readings)

L1 = {"id": "L1", "name": "Level 1", "elevation": 0}
L2 = {"id": "L2", "name": "Level 2", "elevation": 10}
ROOF = {"id": "R", "name": "Roof", "elevation": 20}


def flight(bottom=0.0, risers=9, riser_in=7.0, tread_in=11.0, x0=0.0):
    """One straight flight in feet: nosings `riser_in` apart in height, `tread_in` apart along x, 3 ft wide."""
    r, t = riser_in / 12, tread_in / 12
    return {"id": f"s{bottom}{x0}", "name": "Stair", "bottom_elevation": bottom, "spiral": False,
            "nosings": [[[x0 + n * t, 0, bottom + n * r], [x0 + n * t, 3, bottom + n * r]] for n in range(1, risers)]}


def model(**more):
    d = {"format": "gordium.interior/1", "units": "ft", "levels": [L1, L2], "all_levels": [L1, L2, ROOF],
         "rooms": [{"id": "r1", "name": "Living", "level": "L1", "floor_elevation": 0},
                   {"id": "r2", "name": "Bedroom", "level": "L2", "floor_elevation": 10}],
         "openings": [{"id": "w1", "name": "w1", "room": "r1", "ground_outside": [-0.5, -0.5]},
                      {"id": "w2", "name": "w2", "room": "r1", "ground_outside": -0.25}],
         "doors": [{"id": "d1", "name": "Front", "level": "L1", "sill_elevation": 0, "sides": ["r1", "outside"]}],
         "stairs": [flight()]}
    d.update(more)
    return d


def test_the_sample_shape_offers_all_four_and_never_claims_them():
    d = model()
    got = readings(d)
    assert set(got) == {"basement", "ramp", "alternating_tread_device", "ships_ladder"}
    assert got["ramp"].startswith("each of the 2 rooms has its floor read on its slab")
    assert "outside 2 openings" in got["basement"] and "3.0 in or more" in got["basement"]
    assert "each of the 1 flight" in got["ships_ladder"]
    # review round 3: each device's reading says what that device is
    assert "R318.7.13.1" in got["ships_ladder"] and "alternating tread device" not in got["ships_ladder"]
    assert "BCNYS 202: an alternating tread device is 50 to 70 degrees)" in got["alternating_tread_device"]
    # a reading is never a claim: the description, and what the rules read of it, are as they were
    before = copy.deepcopy(d)
    readings(d)
    assert d == before
    claims, _ = has_none.read(d)
    assert claims == {}


def test_a_kind_already_stated_or_refused_is_never_offered():
    stated = model(has_none=[{"kind": "basement", "source": "ticked by the architect"}])
    assert "basement" not in readings(stated)
    # a claim the measuring refuses (said twice) is still the architect's: not offered over it
    twice = model(has_none=[{"kind": "ships_ladder", "source": "a"}, {"kind": "ships_ladder", "source": "b"}])
    got = readings(twice)
    assert "ships_ladder" not in got and "alternating_tread_device" in got


def test_no_basement_needs_the_ground_read_and_below_the_lowest_floor():
    assert "basement" not in readings(model(openings=[]))                                   # no ground read anywhere
    high = model(openings=[{"id": "w1", "name": "w1", "room": "r1", "ground_outside": [-0.5, 0.25]}])
    assert "basement" not in readings(high)                                                  # ground above the floor
    unread = model(openings=[{"id": "w1", "name": "w1", "room": "r1", "ground_outside": ["low"]}])
    assert "basement" not in readings(unread)
    level = model(openings=[{"id": "w1", "name": "w1", "room": "r1", "ground_outside": 0}])
    assert "basement" in readings(level)                                                     # at the floor: above grade


def test_no_basement_is_never_offered_beside_a_level_or_stair_below_the_rooms():
    below = model(all_levels=[{"id": "B", "name": "T.O. Footing", "elevation": -4}, L1, L2, ROOF])
    assert "basement" not in readings(below)                     # a level below: a basement may be drawn roomless
    foot = model(stairs=[flight(bottom=-8.0)])
    assert "basement" not in readings(foot)


def test_no_basement_is_never_offered_where_the_claim_itself_would_be_refused():
    nodoor = model(doors=[])                     # floors 10 ft apart, no door out: which is at the ground isn't shown
    assert "basement" not in readings(nodoor)
    unknown = model(unknown_spaces=[{"id": "u1"}])                  # an enclosed space of unknown use
    assert "basement" not in readings(unknown)
    off = model(rooms=model()["rooms"] + [{"id": "r3", "name": "Store", "on_plan": False}])
    assert "basement" not in readings(off)


def test_stair_devices_need_every_stair_and_every_flight_shallow():
    assert "ships_ladder" not in readings(model(stairs=[]))                     # nothing drawn: never "none" from nothing
    found = model(stairs_found=[flight()])
    del found["stairs"]
    assert "ships_ladder" not in readings(found)                                # not stated to be every stair
    steep = model(stairs=[flight(), flight(riser_in=9.0, tread_in=6.0, x0=20)])
    assert "alternating_tread_device" not in readings(steep)
    assert "alternating_tread_device" not in readings(model(stairs=[flight(riser_in=RISER_MOST + 0.1)]))
    assert "alternating_tread_device" not in readings(model(stairs=[flight(tread_in=TREAD_LEAST - 0.1)]))
    assert "ships_ladder" in readings(model(stairs=[flight(riser_in=RISER_MOST, tread_in=TREAD_LEAST)]))
    broken = model(stairs=[{"id": "s", "name": "Stair", "bottom_elevation": 0, "nosings": []}])
    assert "ships_ladder" not in readings(broken)                               # a flight not measured


def test_the_constants_are_the_codes_and_below_the_devices_angle():
    import math
    assert (RISER_MOST, TREAD_LEAST, ATD_LEAST_DEGREES) == (8.25, 9.0, 50.0)     # [NY] R318.7.5.1, R318.7.5.2; 202
    assert math.degrees(math.atan2(RISER_MOST, TREAD_LEAST)) < ATD_LEAST_DEGREES


def test_nothing_is_offered_from_what_cant_be_read():
    assert readings(None) == {} and readings([]) == {}
    assert readings(model(units="cubits")) == {}


def test_no_ramp_needs_every_rooms_floor_read_and_none_steeper_than_1_in_20():
    rooms = model()["rooms"]
    unread = model(rooms=[rooms[0], {k: v for k, v in rooms[1].items() if k != "floor_elevation"}])
    assert "ramp" not in readings(unread)                       # a floor not read on its slab (a steep top among why)
    gentle = model(rooms=[{**rooms[0], "floor_slope": WALKING_SLOPE_MOST}, rooms[1]])
    assert "ramp" in readings(gentle)                            # 1:20 is a walking surface
    steep = model(rooms=[{**rooms[0], "floor_slope": WALKING_SLOPE_MOST + 0.001}, rooms[1]])
    assert "ramp" not in readings(steep)
    assert "ramp" not in readings(model(rooms=[{**rooms[0], "floor_slope": "flat"}, rooms[1]]))
    assert "ramp" not in readings(model(unknown_spaces=[{"id": "u1"}]))   # an enclosed space no room says the use of
    assert "ramp" not in readings(model(rooms=[]))                         # nothing read: never "none" from nothing
    assert "ramp" not in readings(model(has_none=[{"kind": "ramp", "source": "ticked"}]))
    # review round 2: something the host doesn't read may be a ramp (a generic model named one): the stairs aren't
    # given as every stair, so no reading
    found = model(stairs_found=[flight()], stairs_not_complete=["a Generic Model could be a ramp"])
    del found["stairs"]
    assert "ramp" not in readings(found)
    assert "ramp" not in readings(model(stairs_not_complete=["a Generic Model could be a ramp"]))


def test_a_new_york_legal_steep_stair_is_read_and_a_device_listed_never_is():
    # review round 1: [NY] RCNYS allows 8 1/4 in risers on 9 in treads (not the model IRC's 7 3/4 and 10)
    assert "ships_ladder" in readings(model(stairs=[flight(riser_in=8.0, tread_in=9.5)]))
    assert "ships_ladder" not in readings(model(stairs=[flight(riser_in=8.5, tread_in=9.5)]))
    # a list of the devices given: the claim would be refused, so no reading is offered over it
    listed = readings(model(alternating_tread_devices=[{"id": "a"}], ships_ladders=[{"id": "s"}]))
    assert "alternating_tread_device" not in listed and "ships_ladder" not in listed


def test_no_basement_needs_the_levels_read_and_every_rooms_floor_placed():
    # review round 1: no levels read, a roomless level below can't be seen; a room with no height could be the lowest
    no_levels = model()
    del no_levels["levels"], no_levels["all_levels"]
    assert "basement" not in readings(no_levels)
    unplaced = model(rooms=model()["rooms"] + [{"id": "r3", "name": "Store", "level": "LB"}])
    assert "basement" not in readings(unplaced)


# ---- the building checklist's facts (GOD-96) -------------------------------------------------------------------------

FLOOR = [[-1, -1], [20, -1], [20, 10], [-1, 10]]


def building(**more):
    """model() with every door side-hinged, a residential function on each room, the walls' ratings given whole, the
    ramps ticked none and the occupancy stated R-2."""
    d = model(**more)
    for door in d["doors"] if isinstance(d["doors"], list) else []:
        if isinstance(door, dict):
            door.setdefault("operation", "side_hinged")
    for r in d["rooms"] if isinstance(d["rooms"], list) else []:
        if isinstance(r, dict):
            r.setdefault("floor", FLOOR)
            r.setdefault("function", "residential")
    d.setdefault("fire_ratings", {"walls": [{"id": "w1", "fire_rating": "1 hr"}, {"id": "w2", "fire_rating": "45 min"}],
                                  "floors": [], "generic_or_mass": []})
    d.setdefault("has_none", [{"kind": "ramp", "source": "ticked by the architect"}])
    d.setdefault("building", {"occupancy_groups": ["R-2"]})
    return d


def test_the_building_facts_are_offered_as_no_and_never_claimed():
    d = building(stairs=[])
    got = readings(d)
    assert {"horizontal_exits", "exterior_exit_stairways"} == set(got) & set(BUILDING_KINDS) == set(BUILDING_KINDS)
    assert "special_fire_protectives" not in got        # review round 4: waits for a door list known whole
    assert got["horizontal_exits"].startswith("each of the 2 walls' types gives a Fire Rating under 2 hours, and")
    assert "1026.2" in got["horizontal_exits"] and "pedestrian walkway" in got["horizontal_exits"]
    assert got["exterior_exit_stairways"].startswith("you stated no stairs and no ramps") and "1027.3" in got["exterior_exit_stairways"]
    before = copy.deepcopy(d)
    readings(d)
    assert d == before
    assert "building" not in d or all(k == "occupancy_groups" for k in d["building"])


def test_a_building_fact_stated_is_never_read():
    for fact in BUILDING_KINDS:
        for said in (True, False):
            d = building(stairs=[], building={"occupancy_groups": ["R-2"], fact: said})
            assert fact not in readings(d), (fact, said)
    # a building block that can't be read may state any of them
    assert not {"horizontal_exits", "exterior_exit_stairways", "accessory_occupancies",
                "special_fire_protectives"} & set(readings(building(stairs=[], building="R-2")))


def test_horizontal_exits_need_every_wall_rated_under_2_hours_and_no_door_marked_one():
    assert "horizontal_exits" in readings(building())
    # a blank is never a No (no Fire Rating typed), nor a rating that can't be read or of 2 hours or more
    for walls in ([{"id": "a", "fire_rating": None}], [{"id": "a", "fire_rating": " "}], [{"id": "a"}],
                  [{"id": "a", "fire_rating": None, "curtain": False}],
                  [{"id": "a", "fire_rating": "2 hr"}], [{"id": "a", "fire_rating": "3 hours"}],
                  [{"id": "a", "fire_rating": "two hours"}], [{"id": "a", "fire_rating": 120}], [], "walls", ["a"]):
        assert "horizontal_exits" not in readings(building(fire_ratings={"walls": walls, "floors": [], "generic_or_mass": []})), walls
    assert "horizontal_exits" not in readings({**building(), "fire_ratings": None})
    # review round 5's superset rule: a curtain wall is read as any wall, so one with no rating typed offers nothing
    # (rounds 1 and 4 each found a curtain-wall case), and one rated 2 hours or more offers nothing
    for curtain in (None, " ", "2 hr", "fire rated", 120):
        d = building()
        d["fire_ratings"]["walls"].append({"id": "c", "fire_rating": curtain, "curtain": True})
        assert "horizontal_exits" not in readings(d), curtain
    d = building()
    d["fire_ratings"]["walls"].append({"id": "c", "fire_rating": "1 hr", "curtain": True})
    assert readings(d)["horizontal_exits"].startswith("each of the 3 walls' types gives a Fire Rating under 2 hours, and")
    # review round 3: a tall Generic Model or Mass may stand for a wall; the list not read may hold one
    for tall in (["g1"], None):
        d = building()
        d["fire_ratings"]["generic_or_mass"] = tall
        assert "horizontal_exits" not in readings(d), tall
    d = building()
    del d["fire_ratings"]["generic_or_mass"]
    assert "horizontal_exits" not in readings(d)
    one = readings(building(fire_ratings={"walls": [{"id": "a", "fire_rating": "1 1/2 hr"}], "generic_or_mass": []}))["horizontal_exits"]
    assert one.startswith("the 1 wall's type gives a Fire Rating under 2 hours, and")              # review round 2
    for kind in ("horizontal_exit", "a door to somewhere", 3):
        d = building()
        d["doors"][0]["exit_kind"] = kind
        assert "horizontal_exits" not in readings(d), kind
    named = building(stairs=[])                         # an exit named with no kind: a mark that can't be read
    named["doors"][0]["exit_id"] = "E1"
    assert "horizontal_exits" not in readings(named) and "exterior_exit_stairways" not in readings(named)
    # review round 5: a word typed that isn't one of Gordium's reaches here as typed, and may be either
    typed = building(stairs=[])
    typed["doors"][0]["exit_word_not_read"] = "Horizontal exit (2 HR)"
    assert "horizontal_exits" not in readings(typed) and "exterior_exit_stairways" not in readings(typed)
    d = building()
    d["doors"][0]["exit_kind"] = "exit_enclosure"                 # another exit: not one
    assert "horizontal_exits" in readings(d)
    assert "horizontal_exits" not in readings(building(doors="none"))


def test_exterior_exit_stairways_need_no_stairs_and_no_ramps_both_stated():
    # review round 5's superset rule: any stair drawn offers nothing (rounds 1 to 3 each found a case where a flight
    # read indoors wasn't: a porch by name, a ceiling over another part of the room, a sloped ceiling)
    assert "exterior_exit_stairways" in readings(building(stairs=[]))
    assert "exterior_exit_stairways" not in readings(building())                            # a flight drawn
    assert "exterior_exit_stairways" not in readings(building(stairs=[], has_none=[]))      # a ramp outside isn't seen
    for gone in ({"stairs": None}, {"stairs": "none"}, {"stairs_not_complete": ["a link"]},
                 {"stairs_found": [flight()]}):
        d = building(stairs=[])
        d.update(gone)
        assert "exterior_exit_stairways" not in readings(d), gone
    del_stairs = building()
    del del_stairs["stairs"]
    assert "exterior_exit_stairways" not in readings(del_stairs)
    marked = building(stairs=[])
    marked["doors"][0]["exit_kind"] = "exterior_stair_or_ramp"
    assert "exterior_exit_stairways" not in readings(marked)
    assert "exterior_exit_stairways" not in readings(building(stairs=[], doors="none"))


def test_accessory_occupancies_are_never_read():
    # review round 5: rooms can't show what isn't one (open parking with no room, beside a lobby on the same story; a
    # roof deck), so no "No" read from them is certain; it waits for GOD-96's follow-up
    d = building(stairs=[])
    for r in d["rooms"]:
        r["use"] = None
    assert "accessory_occupancies" not in readings(d)
    assert "accessory_occupancies" not in KINDS + BUILDING_KINDS


def test_special_fire_protectives_are_never_read_until_the_door_list_is_known_whole():
    # review round 4: doors are sent with a workset closed or a link unloaded, so a rolling fire door may go unread
    assert "special_fire_protectives" not in readings(building())
    assert "special_fire_protectives" not in KINDS + BUILDING_KINDS

