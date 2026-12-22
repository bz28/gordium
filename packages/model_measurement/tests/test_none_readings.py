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


def building(**more):
    """model() on one floor at grade (review round 7: "no stairs" beside more than one floor isn't taken, so nothing
    resting on it is offered), with every wall rated under 2 hours (what the dropped horizontal exits reading rested
    on), the ramps ticked none and the occupancy stated R-2: the readings that wait must offer nothing even here."""
    d = model(levels=[L1], all_levels=[L1, ROOF],
              rooms=[{"id": "r1", "name": "Living", "level": "L1", "floor_elevation": 0},
                     {"id": "r2", "name": "Bedroom", "level": "L1", "floor_elevation": 0}],
              openings=[{"id": "w1", "name": "w1", "room": "r1", "ground_outside": [0, 0]},
                        {"id": "w2", "name": "w2", "room": "r2", "ground_outside": 0}])
    d.update(more)
    d.setdefault("fire_ratings", {"walls": [{"id": "w1", "fire_rating": "1 hr"}, {"id": "w2", "fire_rating": "45 min"}],
                                  "floors": [], "generic_or_mass": []})
    d.setdefault("has_none", [{"kind": "ramp", "source": "ticked by the architect"}])
    d.setdefault("building", {"occupancy_groups": ["R-2"]})
    return d


def test_the_building_fact_is_offered_as_no_and_never_claimed():
    d = building(stairs=[])
    got = readings(d)
    assert BUILDING_KINDS == ("exterior_exit_stairways",)
    assert set(got) & {"exterior_exit_stairways", "horizontal_exits", "accessory_occupancies",
                       "special_fire_protectives"} == {"exterior_exit_stairways"}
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
    assert readings(building(stairs=[], building=None))["exterior_exit_stairways"]


def test_horizontal_exits_are_never_read():
    # review round 6: walls rated under 2 hours are no sign there's no horizontal exit; a horizontal exit with such
    # walls (a mistyped rating, a 2-hour wall drawn as two 1-hour ones) is the failure 1026.2 catches, so a "No" would
    # hide it. Even every wall typed and under 2 hours, no door marked, offers nothing
    d = building(stairs=[])
    d["fire_ratings"]["walls"] = [{"id": "a", "fire_rating": "1 HR"}, {"id": "b", "fire_rating": "1 HR"}]
    assert "horizontal_exits" not in readings(d)
    assert "horizontal_exits" not in KINDS + BUILDING_KINDS


def test_an_exit_mark_that_cant_be_read_offers_nothing():
    assert "exterior_exit_stairways" in readings(building(stairs=[]))
    for mark in ({"exit_id": "E1"},                          # an exit named with no kind (review round 1)
                 {"exit_word_not_read": "Exterior stair"},   # a word typed that isn't Gordium's, as typed (round 5)
                 {"exit_word_not_read": ""},
                 {"exit_kind": "a door to somewhere"}, {"exit_kind": 3}, {"exit_kind": "exterior_stair_or_ramp"}):
        d = building(stairs=[])
        d["doors"][0].update(mark)
        assert "exterior_exit_stairways" not in readings(d), mark
    d = building(stairs=[])
    d["doors"][0]["exit_kind"] = "exterior_at_discharge"               # another exit: not one
    assert "exterior_exit_stairways" in readings(d)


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



def test_exterior_exit_stairways_wait_where_no_stairs_isnt_taken():
    # review round 7: the checker refuses "no stairs" beside more than one floor or two or more stories
    # (interior._stairs_against_floors): a building that may have an upper floor may reach it by an outside stair not
    # drawn yet, so the "No" that rests on the statement isn't offered
    assert "exterior_exit_stairways" in readings(building(stairs=[]))
    two_levels = building(stairs=[])
    two_levels["rooms"][1].update(level="L2", floor_elevation=10)
    two_levels["levels"] = [L1, L2]
    assert "exterior_exit_stairways" not in readings(two_levels)
    for stories in (2, 3.0, (2, "the architect states {n} stories above grade plane")):
        assert "exterior_exit_stairways" not in readings(building(stairs=[]), stories), stories
    assert "exterior_exit_stairways" in readings(building(stairs=[]), 1)
    sunk = building(stairs=[])
    sunk["openings"][0]["ground_outside"] = [-3, -3]                # a floor 3 ft above the ground: a stair to reach it
    assert "exterior_exit_stairways" not in readings(sunk)
    odd = building(stairs=[])
    odd["rooms"][1]["level"] = ["L1"]                               # a level that can't be read may be another floor
    assert "exterior_exit_stairways" not in readings(odd)
    assert "exterior_exit_stairways" not in readings(building(stairs=[], units="parsecs"))   # units not read: nothing


def test_a_building_reading_that_cant_read_the_description_offers_nothing(monkeypatch):
    # review round 8: a building fact's reading that stops (a measurement refused, Stop) or meets a shape it doesn't read
    # offers nothing and never crashes the check; the other readings are kept
    from model_measurement.interior import none_readings
    from model_measurement.interior.stops import Stop
    for err in (Stop("has_none_entry", n=1), TypeError("x"), ValueError("x"), KeyError("x"), AttributeError("x")):
        def fails(description, stated_stories=None, err=err):
            raise err
        monkeypatch.setitem(none_readings._BUILDING_READ, "exterior_exit_stairways", fails)
        got = readings(building(stairs=[]))
        assert "exterior_exit_stairways" not in got and "basement" in got, type(err)


def test_exterior_exit_stairways_need_the_ramps_stated_not_read():
    # review round 7: a "no ramps" that is Gordium's reading (`reading: true`) isn't the architect's statement; the
    # routes and the code scope take only a stated one (routes/__init__.py, code_scope._ramps), and so does this
    assert "exterior_exit_stairways" in readings(building(stairs=[], has_none=[
        {"kind": "ramp", "source": "ticked by the architect", "reading": False}]))
    read_only = building(stairs=[], has_none=[{"kind": "ramp", "source": "Gordium's reading", "reading": True}])
    assert "ramp" in has_none.read(read_only)[0]                  # the claim is taken, as a reading to confirm
    assert "exterior_exit_stairways" not in readings(read_only)
