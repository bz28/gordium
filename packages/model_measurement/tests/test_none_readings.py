"""What the model shows none of, as readings to confirm (model_measurement/interior/none_readings.py, GOD-97): offered
only where nothing is claimed and everything the model gives agrees; never a claim (the rules read only `has_none`).
Synthetic descriptions, the shapes a real model gives (no client model in the repository). Each test fails when its
part of the reading is taken out."""

import copy

from model_measurement.interior import has_none
from model_measurement.interior.none_readings import ATD_LEAST_DEGREES, RISER_MOST, TREAD_LEAST, WALKING_SLOPE_MOST, readings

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


def test_a_none_the_stairs_must_rest_on_isnt_taken_beside_stairs_not_every_one():
    """Review of #572: a reading of none for a ramp, an alternating tread device or a ship's ladder rests on the stairs
    given as every stair (the add-in sends them only while Gordium: These are all the stairs is Yes). Kept on the card
    after it was set to No, one click stated them, and the next check took the ticks: 1011.14, 1011.15 and the ramp
    rules set aside. The add-in now drops such a reading (NoneReadings.Current); the checker, the second guard, takes
    no such "none" beside stairs that aren't every one, whoever ticked it, so their rules need review."""
    ticked = [{"kind": k, "source": "Setup checklist"} for k in has_none.STAIRS_COMPLETE] + \
        [{"kind": "basement", "source": "Setup checklist"}]
    complete = model(has_none=ticked)
    assert set(has_none.read(complete)[0]) == {*has_none.STAIRS_COMPLETE, "basement"}
    # the request the add-in sends with These are all the stairs No: the stairs found only, with its reasons
    found = model(has_none=ticked, stairs_not_complete=["Gordium: These are all the stairs is No on Project Information"])
    found["stairs_found"] = found.pop("stairs")
    claims, problems = has_none.read(found)
    assert set(claims) == {"basement"}                              # the basement's rests on the drawing, not the stairs
    assert len(problems) == 3 and all("These are all the stairs is No" in p for p in problems)
    assert set(has_none.not_taken(found)) == set(has_none.STAIRS_COMPLETE)   # said beside the architect's tick
    # either sign alone refuses: a reason given beside a list, or only the stairs found
    assert set(has_none.read(model(has_none=ticked, stairs_not_complete=["a link not loaded"]))[0]) == {"basement"}
    only_found = model(has_none=ticked)
    only_found["stairs_found"] = only_found.pop("stairs")
    assert set(has_none.read(only_found)[0]) == {"basement"}
    # nothing of the stairs said either way (a description of no stairs data, the houses' Rhino descriptions): as before
    bare = model(has_none=ticked)
    bare.pop("stairs")
    assert set(has_none.read(bare)[0]) == {*has_none.STAIRS_COMPLETE, "basement"}
    # and none of the three is ever offered as a reading there
    assert set(readings({**found, "has_none": []})) <= {"basement"}


def test_the_reasons_alone_refuse_a_stair_none_with_no_stair_list_at_all():
    """Review round 1 of the #572 fix: with These are all the stairs No and no Revit stair found, the add-in sent no stair
    key, and the guard took the ticks. It now sends its reasons (`stairs_not_complete`) whenever it sends no list; the
    reasons alone refuse the three."""
    ticked = [{"kind": k, "source": "Setup checklist"} for k in has_none.STAIRS_COMPLETE]
    d = model(has_none=ticked, stairs_not_complete=["Gordium: These are all the stairs is No on Project Information"])
    d.pop("stairs")
    claims, problems = has_none.read(d)
    assert claims == {} and len(problems) == 3
