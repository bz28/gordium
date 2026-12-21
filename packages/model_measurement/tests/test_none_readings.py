"""What the model shows none of, as readings to confirm (model_measurement/interior/none_readings.py, GOD-97): offered
only where nothing is claimed and everything the model gives agrees; never a claim (the rules read only `has_none`).
Synthetic descriptions, the shapes a real model gives (no client model in the repository). Each test fails when its
part of the reading is taken out."""

import copy

from model_measurement.interior import has_none
from model_measurement.interior.none_readings import (ATD_LEAST_DEGREES, BUILDING_KINDS, KINDS, OCCUPANCY_GROUPS, RISER_MOST, TREAD_LEAST,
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
    """model() with every door side-hinged, the rooms' floors drawn round the flight, a residential function each,
    the stairs' room, the walls' ratings given whole, the ramps ticked none and the occupancy stated R-2."""
    d = model(**more)
    for door in d["doors"] if isinstance(d["doors"], list) else []:
        if isinstance(door, dict):
            door.setdefault("operation", "side_hinged")
    for r in d["rooms"]:
        r.setdefault("floor", FLOOR)
        r.setdefault("function", "residential")
        r.setdefault("ceilings", [[[x, y, r["floor_elevation"] + 9] for x, y in FLOOR]])
    d.setdefault("fire_ratings", {"walls": [{"id": "w1", "fire_rating": "1 hr"}, {"id": "w2", "fire_rating": "45 min"},
                                            {"id": "w3", "fire_rating": None, "curtain": True}], "floors": [],
                                  "generic_or_mass": []})
    d.setdefault("has_none", [{"kind": "ramp", "source": "ticked by the architect"}])
    d.setdefault("building", {"occupancy_groups": ["R-2"]})
    return d


def test_the_building_facts_are_offered_as_no_and_never_claimed():
    d = building()
    got = readings(d)
    assert {"horizontal_exits", "exterior_exit_stairways", "accessory_occupancies"} <= set(got)
    assert "special_fire_protectives" not in got        # review round 4: waits for a door list known whole
    assert got["horizontal_exits"].startswith("each of the 2 walls' types gives a Fire Rating under 2 hours (1 curtain wall besides)")
    assert "1026.2" in got["horizontal_exits"]
    assert "each of the 1 flight drawn" in got["exterior_exit_stairways"] and "1027.3" in got["exterior_exit_stairways"]
    assert "R-2 alone" in got["accessory_occupancies"] and "508.2" in got["accessory_occupancies"]
    assert got["accessory_occupancies"].startswith("each of the 2 rooms is a Group R room by its Function")
    before = copy.deepcopy(d)
    readings(d)
    assert d == before
    assert "building" not in d or all(k == "occupancy_groups" for k in d["building"])


def test_a_building_fact_stated_is_never_read():
    for fact in ("horizontal_exits", "exterior_exit_stairways", "accessory_occupancies"):
        for said in (True, False):
            d = building(building={"occupancy_groups": ["R-2"], fact: said})
            assert fact not in readings(d), (fact, said)
    # a building block that can't be read may state any of them
    assert not {"horizontal_exits", "exterior_exit_stairways", "accessory_occupancies",
                "special_fire_protectives"} & set(readings(building(building="R-2")))


def test_horizontal_exits_need_every_wall_rated_under_2_hours_and_no_door_marked_one():
    assert "horizontal_exits" in readings(building())
    # review round 1: a blank is never a No (no Fire Rating typed); a curtain wall is never a fire barrier
    for walls in ([{"id": "a", "fire_rating": None}], [{"id": "a", "fire_rating": " "}], [{"id": "a"}],
                  [{"id": "a", "fire_rating": None, "curtain": False}],
                  [{"id": "a", "fire_rating": "2 hr"}], [{"id": "a", "fire_rating": "3 hours"}],
                  [{"id": "a", "fire_rating": "two hours"}], [{"id": "a", "fire_rating": 120}], [], "walls", ["a"]):
        assert "horizontal_exits" not in readings(building(fire_ratings={"walls": walls, "floors": [], "generic_or_mass": []})), walls
    assert "horizontal_exits" not in readings({**building(), "fire_ratings": None})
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
    assert "horizontal_exits" not in readings(building(fire_ratings={"walls": [{"id": "a", "curtain": True}], "generic_or_mass": []}))
    # review round 4: a rated curtain wall system is read as any wall
    for rated in ("2 hr", "fire rated", 120):
        d = building()
        d["fire_ratings"]["walls"][2]["fire_rating"] = rated
        assert "horizontal_exits" not in readings(d), rated
    d = building()
    d["fire_ratings"]["walls"][2]["fire_rating"] = "1 hr"
    assert readings(d)["horizontal_exits"].startswith("each of the 3 walls' types gives a Fire Rating under 2 hours, and")
    for kind in ("horizontal_exit", "a door to somewhere", 3):
        d = building()
        d["doors"][0]["exit_kind"] = kind
        assert "horizontal_exits" not in readings(d), kind
    named = building()                                  # an exit named with no kind: a mark that can't be read
    named["doors"][0]["exit_id"] = "E1"
    assert "horizontal_exits" not in readings(named) and "exterior_exit_stairways" not in readings(named)
    d = building()
    d["doors"][0]["exit_kind"] = "exit_enclosure"                 # another exit: not one
    assert "horizontal_exits" in readings(d)
    assert "horizontal_exits" not in readings(building(doors="none"))


def test_exterior_exit_stairways_need_every_stair_in_a_room_and_no_ramps_stated():
    assert "exterior_exit_stairways" in readings(building())
    assert "exterior_exit_stairways" not in readings(building(has_none=[]))                 # a ramp outside isn't seen
    assert "exterior_exit_stairways" not in readings(building(stairs_not_complete=["a link"]))
    assert "exterior_exit_stairways" not in readings(building(stairs=[]))
    outside = building()
    for r in outside["rooms"]:
        r["floor"] = [[30, 30], [40, 30], [40, 40], [30, 40]]                 # the flight stands over no room
    assert "exterior_exit_stairways" not in readings(outside)
    porch = building()
    porch["rooms"][0]["function"] = "porch"
    assert "exterior_exit_stairways" not in readings(porch)
    # review round 1: a porch known by its name, or by a function word that can't be told, isn't indoors
    named = building()
    named["rooms"][0].update({"function": None, "name": "Porch"})
    assert "exterior_exit_stairways" not in readings(named)
    unclear = building()
    unclear["rooms"][0]["function"] = "covered porch"
    assert "exterior_exit_stairways" not in readings(unclear)
    # covered in plan is not indoors: a flight above its room's ceiling (a stoop over a room below), or a room with no
    # ceiling read
    low = building()
    low["rooms"][0]["ceilings"] = [[[x, y, 2] for x, y in FLOOR]]
    assert "exterior_exit_stairways" not in readings(low)
    bare = building()
    bare["rooms"][0]["ceilings"] = []
    assert "exterior_exit_stairways" not in readings(bare)
    # review round 2: the ceiling over the nosing, never the room's highest elsewhere (a vault beside a flat part)
    vault = building()
    vault["rooms"][0]["ceilings"] = [[[-1, -1, 2], [20, -1, 2], [20, 10, 2], [-1, 10, 2]],
                                     [[30, 30, 18], [40, 30, 18], [40, 40, 18]]]
    assert "exterior_exit_stairways" not in readings(vault)
    # review round 3: a sloped piece's lowest point, never its peak (a shed roof the flight runs up outside)
    shed = building()
    shed["rooms"][0]["ceilings"] = [[[-1, -1, 0.5], [20, -1, 0.5], [20, 10, 12], [-1, 10, 12]]]
    assert "exterior_exit_stairways" not in readings(shed)
    marked = building()
    marked["doors"][0]["exit_kind"] = "exterior_stair_or_ramp"
    assert "exterior_exit_stairways" not in readings(marked)


def test_accessory_occupancies_need_one_group_and_every_room_of_it_or_serving_it():
    assert "accessory_occupancies" in readings(building())
    # review round 4: a stated group that isn't one of the code's (two in one word), or a dormitory beside R-3
    for groups in (["R-2", "B"], [], None, "R-2", [3], ["R-2, S-2"], ["RESIDENTIAL+B"], ["R"]):
        assert "accessory_occupancies" not in readings(building(building={"occupancy_groups": groups})), groups
    assert "accessory_occupancies" not in readings(building(building={"occupancy_groups": ["B"]}))   # residential rooms
    assert "accessory_occupancies" in readings(building(building={"occupancy_groups": ["r-3"]}))
    dorm = building(building={"occupancy_groups": ["R-3"]})
    dorm["rooms"][0]["function"] = "dormitory"
    assert "accessory_occupancies" not in readings(dorm)
    dorm["building"]["occupancy_groups"] = ["R-2"]
    assert "accessory_occupancies" in readings(dorm)
    from design_checker.code_scope import GROUPS
    assert OCCUPANCY_GROUPS == GROUPS                                          # the checker's own list
    for change in ({"function": "business"}, {"function": "mercantile"}, {"function": None, "use": "other"},
                   {"function": None, "use": "accessory_storage"}, {"function": None, "use": "workroom"},
                   {"function": None, "use": "day_care"}, {"function": 7}, {"function": None, "use": "kitchen"},
                   # review round 1: a use beside a residential function that may be its own occupancy
                   {"use": "day_care"}, {"use": "workroom"}, {"use": "accessory_storage"}, {"use": "kitchen"}):
        d = building()
        d["rooms"][1].update(change)
        assert "accessory_occupancies" not in readings(d), change
    served = building()
    served["rooms"][1].update({"function": None, "use": "toilet"})
    assert "accessory_occupancies" in readings(served)
    # review round 1: a room only holding a stair may be a basement or garage; an exit stair enclosure is none
    stair_room = building()
    stair_room["rooms"][0].update({"function": None, "use": "other"})        # the room the flight stands in
    assert "accessory_occupancies" not in readings(stair_room)
    stair_room["doors"][0]["exit_kind"] = "exit_enclosure"                   # its door marked an exit enclosure's
    assert "accessory_occupancies" in readings(stair_room)
    beside = copy.deepcopy(stair_room)                                       # the marked door's other side
    beside["rooms"][1].update({"function": None, "use": "other"})
    beside["doors"][0]["sides"] = ["r1", "r2"]
    assert "accessory_occupancies" not in readings(beside)
    # review round 2: both sides of the marked door hold a flight (a garage's open stair beside the enclosure)
    both = copy.deepcopy(stair_room)
    both["stairs"].append(flight(bottom=10.0))
    both["rooms"][1].update({"function": None, "use": "other"})
    both["doors"][0]["sides"] = ["r1", "r2"]
    assert "accessory_occupancies" not in readings(both)
    odd = building()                                                       # a room id that isn't text: no crash
    odd["rooms"][1].update({"function": None, "use": None, "id": ["r2"]})
    assert "accessory_occupancies" not in readings(odd)
    for kind in ("unknown_spaces", "rooms_not_read"):
        assert "accessory_occupancies" not in readings(building(**{kind: [{"id": "x"}]})), kind


def test_special_fire_protectives_are_never_read_until_the_door_list_is_known_whole():
    # review round 4: doors are sent with a workset closed or a link unloaded, so a rolling fire door may go unread
    assert "special_fire_protectives" not in readings(building())
    assert "special_fire_protectives" not in KINDS + BUILDING_KINDS

