"""A "no basements" claim beside a floor of rooms below the way in (model_measurement/interior/has_none.py
below_entrance; Revit eval 2026-12-15, U2): on a model shaped as the Europa permit model was read (a Basement Floor
level 7 ft 4 1/2 in below the 1st floor, a room on it, every door out on the 1st floor, no ground given at any
opening), the architect's one click on "None of the others" stated "no basements" and the claim was taken, so the
basement rules read "doesn't apply". Synthetic data of the same shape (no client model in the repository). The claim
is refused there (needs review), never accepted on more than before."""

from model_measurement.interior import has_none

LEVELS = [{"id": "L1", "name": "1st floor", "elevation": 0}, {"id": "B", "name": "Basement Floor", "elevation": -7.375},
          {"id": "M", "name": "Mercantile", "elevation": -0.895833}, {"id": "L2", "name": "2nd Floor", "elevation": 13}]
CLAIM = [{"kind": "basement", "source": "ticked by the architect (Gordium: This house has no basements: Yes)"}]


def room(rid, level, **more):
    return {"id": rid, "name": rid, "level": level, **more}


def door(did, level, sill, sides=("r1", "outside")):
    return {"id": did, "name": did, "level": level, "sill_elevation": sill, "sides": list(sides)}


def model(rooms, doors, levels=LEVELS):
    return {"format": "gordium.interior/1", "units": "ft", "levels": levels, "all_levels": levels, "rooms": rooms,
            "doors": doors, "openings": [], "has_none": CLAIM}


def taken(d) -> bool:
    claims, _ = has_none.read(d)
    return "basement" in claims


def test_a_room_on_a_level_below_every_door_out_refuses_no_basements():
    d = model([room("Kitchen", "L1", floor_elevation=0), room("Dining", "L1"), room("Existing Basement (26)", "B")],
              [door("Main door", "L1", 0), door("Side door", "L1", 0.083)])
    claims, problems = has_none.read(d)
    assert "basement" not in claims
    assert any("Basement Floor" in p and "7.4 ft below door Main door" in p for p in problems), problems
    low = has_none.below_entrance(d)
    assert low["level"] == "Basement Floor" and low["elevation"] == -7.375 and low["rooms"] == 1


def test_a_step_down_within_a_floor_and_upper_stories_leave_the_claim_taken():
    # a mercantile 10 3/4 in down, a second floor above: no floor below the way in
    d = model([room("Bar", "L1"), room("Mercantile Storage", "M"), room("Bedroom", "L2")], [door("Main door", "L1", 0)])
    assert taken(d)
    assert has_none.below_entrance(d) is None


def test_a_walk_out_is_left_to_the_ground_given():
    # a floor with its own door out (a walk-out) isn't below the way in: the lowest door out is the way in at the ground
    # (review of #487, F1). Whether it stands below the uphill ground is below_ground's, with the ground given
    d = model([room("Rec room", "B"), room("Living", "L1")], [door("Patio door", "B", -7.375), door("Front", "L1", 0)])
    assert has_none.below_entrance(d) is None
    assert taken(d)
    uphill = {"id": "w1", "name": "w1", "ground_outside": -2}
    d = {**d, "rooms": [room("Rec room", "B", floor_elevation=-7.375), room("Living", "L1")], "openings": [uphill]}
    assert not taken(d)                # the ground given above its floor: refused, as before


def test_an_upper_floor_door_out_leaves_the_ground_floor_alone():
    # a two-storey house with an upstairs balcony door (or a second unit's door at the top of an exterior stair): the
    # ground floor isn't below the way in (review of #487, F1: it was measured against the highest door out, so the
    # ground floor was named a basement 10 ft below door Balcony)
    levels = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}]
    d = model([room("Kitchen", "L1"), room("Bedroom", "L2")],
              [door("Front", "L1", 0, ("Kitchen", "outside")), door("Balcony", "L2", 10, ("Bedroom", "outside"))], levels)
    assert has_none.below_entrance(d) is None
    assert taken(d) is True


def test_a_floor_below_every_door_out_is_still_refused_with_an_upper_door_out():
    # the lowest door out on the 1st floor, a balcony door above: the Basement Floor is still below the way in
    d = model([room("Living", "L1"), room("Bedroom", "L2"), room("Rec room", "B")],
              [door("Front", "L1", 0), door("Balcony", "L2", 13)])
    low = has_none.below_entrance(d)
    assert low["level"] == "Basement Floor" and "7.4 ft below door Front" in low["what"]
    assert not taken(d)


def test_floors_apart_with_no_door_out_placed_refuse():
    d = model([room("Living", "L1"), room("Rec room", "B")], [])
    assert not taken(d)
    assert "no door to the outside shows which floor is at the ground" in has_none.below_entrance(d)["what"]


def test_one_floor_of_rooms_is_never_compared():
    assert taken(model([room("Living", "L1"), room("Kitchen", "L1")], []))


def test_inches_are_read_as_inches():
    levels = [{"id": "L1", "name": "1st", "elevation": 0}, {"id": "B", "name": "Cellar", "elevation": -40}]
    d = {**model([room("Living", "L1"), room("Cellar room", "B")], [door("Front", "L1", 0)], levels), "units": "in"}
    assert taken(d)                    # 40 in down: within 4 ft
    levels[1]["elevation"] = -90
    assert not taken(d)
