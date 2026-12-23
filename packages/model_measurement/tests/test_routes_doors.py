"""Each door's `means_of_egress_door` part (model_measurement/routes/doors.py, section group 6a): every door the
description gives is a part, and its clear width and height come ONLY from the maker's stated clear opening, never
from the door's plan width alone, its size or its leaf (the hard condition: a door with none isn't measured, so
BCNYS 1010.1.1 needs review for it, never a pass)."""

import copy
import sys
from pathlib import Path

import pytest

from model_measurement import routes
from model_measurement.routes import measure
from model_measurement.routes.doors import door_parts
from model_measurement.routes.floor import read
from model_measurement.routes.stops import STOPS

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402

DOOR_KEYS = {"door_no_stated_clear", "door_clear_not_read", "door_clear_disagree", "door_leaves_not_given",
             "door_leaves_not_read", "door_exit_kind_not_read", "door_sides_not_read", "door_side_no_use",
             "door_side_use_not_read",
             "door_side_room_not_read",
             # section group 6b: each door's kind and swing
             "egress_side_unclear", "door_swing_not_given", "door_swing_not_read", "door_operation_not_given",
             "door_operation_other", "door_not_on_routes",
             # section group 6e: what latches or locks each door
             "door_hardware_not_given", "door_hardware_not_read", "door_electric_lock_not_asked",
             # whose egress passes through each door (routes/serves.py)
             "door_load_not_on_routes", "door_load_rooms_unread", "door_load_unknown_space", "door_load_other_levels",
             "door_load_other_levels_unplaced", "door_load_from_levels",
             "door_load_no_way_out"}
STATED = {"width": 34 / 12, "height": 80 / 12, "source": "maker's catalogue, p.4"}


def _office(**door_more):
    """A room 0 to 20 by 0 to 15 on a corridor 15.5 to 23.5 (its door at (10, 15.25)), the corridor's exit west."""
    d = door("d", (10, 15.25), (1, 0), ("r", "c"), width=34 / 12)
    d.update(door_more)
    x = door("x", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="A")
    return description([room("r", rect(0, 0, 20, 15), use="other", lockable=True),
                        room("c", rect(0, 15.5, 30, 23.5))], [d, x])


def _parts(desc):
    return {p["id"]: p for p in measure(desc)["parts"]["means_of_egress_door"]}


def _why(part, measure_name):
    return part["not_measured"][measure_name]


def test_a_door_with_a_stated_clear_opening_has_its_sizes_and_sides():
    got = _parts(_office(stated_clear=dict(STATED), leaves=1))
    d = got["d"]
    assert d["within"] == "L1" and d["name"] == "d"
    assert d["measures"]["moe_door_clear_width"] == pytest.approx(34)
    assert d["measures"]["moe_door_clear_height"] == pytest.approx(80)
    assert d["measures"]["moe_door_leaves"] == 1
    assert d["measures"]["moe_door_exit"] is False and d["measures"]["moe_door_exterior"] is False
    assert d["measures"]["moe_door_to_corridor"] is True
    assert d["measures"]["moe_door_to_room_under_10_sf"] is False
    x = got["x"]
    assert x["measures"]["moe_door_exit"] is True and x["measures"]["moe_door_exterior"] is True
    assert x["more"]["exit_kind"] == "exterior_at_discharge"


def test_the_hard_condition_no_stated_clear_opening_no_size_whatever_the_plan_says():
    """The plan's clear width is what the routes pass a door by, but alone it is never the door's clear width here:
    no stated clear opening, neither size is measured (and the routes still read the door)."""
    got = measure(_office())
    d = {p["id"]: p for p in got["parts"]["means_of_egress_door"]}["d"]
    for m in ("moe_door_clear_width", "moe_door_clear_height"):
        assert m not in d["measures"]
        assert _why(d, m) == STOPS["door_no_stated_clear"].format(name="d")
    assert not got["parts"]["story"][0]["not_measured"].get("story_exit_count")   # the routes read it as before


def test_a_malformed_stated_clear_opening_gives_neither_size():
    for bad in ({"width": 34 / 12, "source": "x"}, {"width": 34 / 12, "height": 80 / 12}, "34 x 80",
                {**STATED, "depth": 1}, {**STATED, "width": 0}):
        d = _parts(_office(stated_clear=bad))["d"]
        for m in ("moe_door_clear_width", "moe_door_clear_height"):
            assert m not in d["measures"], bad
            assert _why(d, m).startswith("the door d's clear opening isn't read: "), bad


def test_a_plan_width_that_disagrees_with_the_stated_one_leaves_the_width_unmeasured():
    d = _office(stated_clear=dict(STATED))
    d["doors"][0]["plan"]["clear_width"] = 36 / 12
    got = _parts(d)["d"]
    assert "moe_door_clear_width" not in got["measures"]
    assert _why(got, "moe_door_clear_width") == STOPS["door_clear_disagree"].format(name="d", where="plan", size="width",
                                                                              other=36.0, stated=34.0)
    assert got["measures"]["moe_door_clear_height"] == pytest.approx(80)        # its height is the maker's still
    d["doors"][0]["plan"]["clear_width"] = (34 + 1 / 32) / 12                      # within 1/16 in: the same
    assert _parts(d)["d"]["measures"]["moe_door_clear_width"] == pytest.approx(34)
    d["doors"][0]["plan"]["clear_width"] = "wide"
    assert _why(_parts(d)["d"], "moe_door_clear_width").startswith("the door d's clear opening isn't read: ")


def test_a_door_the_routes_cant_read_is_still_a_part():
    """No plan: the routes can't place it (its story's routes need review), but it is still a door of the building:
    its part is there, measured from its stated clear opening, so a rule over every door never passes without it."""
    d = _office(stated_clear=dict(STATED))
    del d["doors"][0]["plan"]
    got = measure(d)
    parts = {p["id"]: p for p in got["parts"]["means_of_egress_door"]}
    assert parts["d"]["measures"]["moe_door_clear_width"] == pytest.approx(34)
    assert "story_exit_count" in got["parts"]["story"][0]["not_measured"]


def test_leaves_stated_or_not():
    assert _why(_parts(_office())["d"], "moe_door_leaves") == STOPS["door_leaves_not_given"].format(name="d")
    assert _parts(_office(leaves=2))["d"]["measures"]["moe_door_leaves"] == 2
    for bad in (3, 0, True, "1", 1.5):
        assert _why(_parts(_office(leaves=bad))["d"], "moe_door_leaves").startswith("the door d gives its leaves as")


def test_the_leaves_meaning_gives_the_mullioned_pair_reading():
    """A pair with a mullion is two openings, each needing the 32 in: 1 only at the narrower leaf's own clear width.
    The part's meanings (what the rulebook and spreadsheet show), this module's own account and the width rule's
    reason and notes (the notes recording it as Gordium's reading of 1010.1.1's "each door opening") all say so; a
    "no mullion" reading alone would let a mullioned pair be stated 1 at the pair's whole width."""
    import yaml

    import model_measurement.routes.doors as doors
    from rule_format.rulebook import load
    root = Path(__file__).resolve().parents[3]
    kinds = yaml.safe_load((root / "packages/rule_format/rule_format/parts.yaml").read_text(encoding="utf-8"))
    meaning = kinds["means_of_egress_door"]["measures"]["moe_door_leaves"]["meaning"]
    for words in (meaning, " ".join(doors.__doc__.split())):
        assert "a pair with a mullion is two openings, each needing the 32 in" in words
        assert "narrower leaf's own opening" in words
    width = kinds["means_of_egress_door"]["measures"]["moe_door_clear_width"]["meaning"]
    assert "for a pair with no mullion, the whole opening's" in width and "narrower leaf's own opening" in width
    rules = (root / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general.yaml")
    rule = next(r for r in load(rules)["rules"]                  # read whole: one file per chapter
                if r["id"] == "general.bc_1010_1_1_door_width")
    assert "a mullioned pair not stated at its narrower leaf's own opening" in rule["review_when"][0]["reason"]
    assert "Gordium's reading" in rule["notes"] and "a pair with a mullion between its leaves is two door openings" in " ".join(
        rule["notes"].split())
    assert "else 2 (needs review at 32 in or more)" in " ".join(rule["notes"].split())   # under 32 in it fails


def test_a_swing_not_given_never_says_why_it_is_missing():
    # door swing review round 1: the Revit reader leaves swings_into out for many reasons where a swing is drawn (both
    # sides, an arc in the wall, rooms not found, a read-only model), and a description from another host has no plan
    # symbol at all: the reason never claims the model draws none
    words = STOPS["door_swing_not_given"].format(name="d")
    assert "draws no swing" not in words and "no mark" not in words
    assert "notes" not in words              # round 2: the reading's notes aren't shown to the architect
    assert _why(_parts(_office())["d"], "moe_door_swings_with_egress") == words


def test_an_exit_kind_not_read_is_not_measured():
    d = _office()
    d["doors"][0]["exit_kind"] = "fire_escape"
    assert _why(_parts(d)["d"], "moe_door_exit").startswith("the door d gives its kind of exit as")


def test_sides_not_read_leave_the_side_facts_unmeasured():
    d = _office()
    d["doors"][0]["sides"] = ["r"]
    got = _parts(d)["d"]
    for m in ("moe_door_exterior", "moe_door_to_corridor", "moe_door_to_room_under_10_sf"):
        assert _why(got, m) == STOPS["door_sides_not_read"].format(name="d")


def test_a_side_that_is_no_room_read_leaves_what_it_would_settle_unmeasured():
    d = _office()
    d["unknown_spaces"] = [{"id": "q", "name": "Space 9", "level": "L1"}]
    d["doors"][0]["sides"] = ["q", "c"]
    got = _parts(d)["d"]
    assert got["measures"]["moe_door_to_corridor"] is True                     # one side is a corridor: settled
    assert _why(got, "moe_door_to_room_under_10_sf").startswith("a side of the door d is 'q', which is an enclosed")
    d["doors"][0]["sides"] = ["r", "nowhere"]
    got = _parts(d)["d"]
    assert _why(got, "moe_door_to_corridor").startswith("a side of the door d is 'nowhere', which is not a room given")


def test_a_room_with_no_use_may_be_a_corridor():
    d = _office()
    del d["rooms"][0]["use"]
    d["doors"][1]["sides"] = ["r", "outside"]
    d["doors"][1]["plan"]["centre"] = [-0.25, 7.5]
    got = _parts(d)
    assert _why(got["x"], "moe_door_to_corridor") == STOPS["door_side_no_use"].format(name="x", room="r")
    assert got["d"]["measures"]["moe_door_to_corridor"] is True                # its other side is the corridor


def test_a_room_under_10_sq_ft_and_a_room_not_read():
    d = _office()
    d["rooms"].append(room("k", rect(20.5, 0, 23.5, 3.25), use="closet"))     # 9.75 sq ft
    d["doors"].append(door("kd", (22, 3.5), (1, 0), ("k", "c")))
    got = _parts(d)
    assert got["kd"]["measures"]["moe_door_to_room_under_10_sf"] is True
    big = copy.deepcopy(d)
    big["rooms"][-1]["floor"] = [list(p) for p in rect(20.5, 0, 23.5, 3.34)]   # 10.02 sq ft
    big["doors"][-1]["plan"]["centre"] = [22, 3.59]
    assert _parts(big)["kd"]["measures"]["moe_door_to_room_under_10_sf"] is False
    d["rooms"][-1]["floor"] = "not an outline"
    assert _why(_parts(d)["kd"], "moe_door_to_room_under_10_sf") == STOPS["door_side_room_not_read"].format(
        name="kd", room="k")


def test_the_doors_not_read_no_parts():
    d = _office()
    del d["doors"]
    assert measure(d)["parts"]["means_of_egress_door"] is None
    assert door_parts({**_office(), "doors": "none"}, read(_office())) is None
    assert door_parts({**_office(), "units": "cubits"}, read(_office())) is None


def test_a_door_given_twice_or_without_an_id_is_its_own_part():
    d = _office()
    d["doors"].append(copy.deepcopy(d["doors"][0]))
    d["doors"].append({**copy.deepcopy(d["doors"][0]), "id": None})
    ids = [p["id"] for p in door_parts(d, read(_office()))]
    assert ids == ["d", "x", "door #3", "door #4"]


def test_sizes_in_inches_whatever_the_description_units():
    d = _office(stated_clear={"width": 34, "height": 80, "source": "maker"})
    d["units"] = "in"
    for r in d["rooms"]:
        r["floor"] = [[x * 12, y * 12] for x, y in r["floor"]]
    for x in d["doors"]:
        x["plan"] = {k: ([v[0] * 12, v[1] * 12] if k == "centre" else v * 12 if k in ("clear_width", "wall_thickness")
                         else v) for k, v in x["plan"].items()}
    d["doors"][0]["plan"]["clear_width"] = 34
    got = _parts(d)["d"]
    assert got["measures"]["moe_door_clear_width"] == pytest.approx(34)
    assert got["measures"]["moe_door_clear_height"] == pytest.approx(80)


def _drawn(width_in=34.0, height_in=80.0):
    """A side-hinged door drawn as the house reading measures it (feet, as the layouts): pin at the hinge-side
    corner, a 1 3/4 in leaf, its clear width latch stop less the open leaf's face, its height head stop less threshold."""
    ft = 1 / 12
    latch = width_in + 1.75
    return {"operation": "side_hinged", "hinge_side": "left", "stops": {"hinge": 0, "latch": latch * ft},
            "hinge_pin": [0, 1.75 * ft], "leaf_closed": [[0, 0], [latch * ft, 1.75 * ft]],
            "threshold_top": 0, "head_stop_bottom": height_in * ft}


def test_a_drawn_door_that_disagrees_with_its_stated_opening_leaves_that_size_unmeasured():
    """Review round 1 of section group 6a (P0): a door stated 34 by 84 in but drawn 70 in high was measured at 84 and
    passed 1010.1.1's 80 in. Every figure given for a size must agree with the maker's within 1/16 in, the drawn door
    as the house reading measures it (its stops, hinge pin and leaf; its threshold and head stop), else that size
    isn't measured; where they agree the smallest counts (round 2): never the larger, never a figure off the maker's."""
    tall = {**STATED, "height": 84 / 12}
    got = _parts(_office(stated_clear=tall, **_drawn(34, 70)))["d"]
    assert "moe_door_clear_height" not in got["measures"]
    assert _why(got, "moe_door_clear_height") == STOPS["door_clear_disagree"].format(
        name="d", where="drawing", size="height", other=70.0, stated=84.0)
    assert got["measures"]["moe_door_clear_width"] == pytest.approx(34)            # its drawn width agrees
    got = _parts(_office(stated_clear=dict(STATED), **_drawn(28.75, 80)))["d"]
    assert "moe_door_clear_width" not in got["measures"]
    assert _why(got, "moe_door_clear_width") == STOPS["door_clear_disagree"].format(
        name="d", where="drawing", size="width", other=28.75, stated=34.0)
    assert got["measures"]["moe_door_clear_height"] == pytest.approx(80)
    got = _parts(_office(stated_clear=dict(STATED), **_drawn(34 + 1 / 32, 80 - 1 / 32)))["d"]   # within 1/16 in
    assert got["measures"]["moe_door_clear_width"] == pytest.approx(34)                 # the smaller: the maker's
    # review round 2: within 1/16 in the smaller counts, never the maker's larger: 80 in stated, 79 31/32 drawn
    assert got["measures"]["moe_door_clear_height"] == pytest.approx(80 - 1 / 32) and got["measures"][
        "moe_door_clear_height"] < 80
    d = _office(stated_clear=dict(STATED))
    d["doors"][0]["plan"]["clear_width"] = (34 - 1 / 32) / 12                         # the plan's width, smaller
    assert _parts(d)["d"]["measures"]["moe_door_clear_width"] == pytest.approx(34 - 1 / 32)


def test_a_drawing_that_cant_be_measured_leaves_its_size_unmeasured():
    """A door drawn but not measurable from its drawing (a stop missing, a sliding door's stops, a head stop under
    the threshold) gets no size of that kind, even with a maker's figure: that figure could be more than the door."""
    bad = _drawn()
    del bad["stops"]["latch"]
    got = _parts(_office(stated_clear=dict(STATED), **bad))["d"]
    assert _why(got, "moe_door_clear_width").startswith("the door d's clear opening isn't read: ")
    assert got["measures"]["moe_door_clear_height"] == pytest.approx(80)
    sliding = {**_drawn(), "operation": "sliding"}
    assert "moe_door_clear_width" not in _parts(_office(stated_clear=dict(STATED), **sliding))["d"]["measures"]
    low = {"threshold_top": 1, "head_stop_bottom": 0}
    got = _parts(_office(stated_clear=dict(STATED), **low))["d"]
    assert _why(got, "moe_door_clear_height").startswith("the door d's clear opening isn't read: ")
    assert got["measures"]["moe_door_clear_width"] == pytest.approx(34)


# ---- section group 6b (2026-11-25): each door's kind (1010.1.2) and swing (1010.1.2.1) -------------------------------

def test_a_doors_kind_from_its_stated_operation():
    for op, want in (("side_hinged", True), ("sliding", False), ("folding", False), ("pocket", False)):
        assert _parts(_office(operation=op))["d"]["measures"]["moe_door_swinging"] is want, op
    assert _why(_parts(_office())["d"], "moe_door_swinging") == STOPS["door_operation_not_given"].format(name="d")
    assert _why(_parts(_office(operation="other"))["d"], "moe_door_swinging") == STOPS["door_operation_other"].format(
        name="d")
    assert "moe_door_swinging" not in _parts(_office(operation="revolving"))["d"]["measures"]


def test_a_door_swings_with_egress_where_it_swings_into_the_side_egress_travel_goes_into():
    """The room's door to the corridor: egress travel goes from the room (its exit access door) into the corridor;
    the corridor's exit door to the outside: outside. Stated swinging into those sides, each swings with egress;
    stated the other way, against."""
    got = _parts(_office(swings_into="c"))
    assert got["d"]["measures"]["moe_door_swings_with_egress"] is True and got["d"]["more"]["egress_into"] == "c"
    assert _parts(_office(swings_into="r"))["d"]["measures"]["moe_door_swings_with_egress"] is False
    d = _office()
    d["doors"][1]["swings_into"] = "outside"
    assert _parts(d)["x"]["measures"]["moe_door_swings_with_egress"] is True
    d["doors"][1]["swings_into"] = "c"
    assert _parts(d)["x"]["measures"]["moe_door_swings_with_egress"] is False


def test_a_swing_not_stated_or_not_read_or_a_direction_not_known_leaves_it_unmeasured():
    assert _why(_parts(_office())["d"], "moe_door_swings_with_egress") == STOPS["door_swing_not_given"].format(name="d")
    for bad in ("nowhere", 1, ["c"]):
        assert _why(_parts(_office(swings_into=bad))["d"], "moe_door_swings_with_egress").startswith(
            "the door d says it swings into"), bad
    # a door between two rooms that both lead out through it: which way egress goes isn't known
    d = description([room("a", rect(0, 0, 10, 10), use="other", lockable=True),
                     room("b", rect(10.5, 0, 20, 10), use="other", lockable=True)],
                    [door("ab", (10.25, 5), (0, 1), ("a", "b"), swings_into="b"),
                     door("xa", (-0.25, 5), (0, 1), ("a", "outside"), exit_id="A"),
                     door("xb", (20.25, 5), (0, 1), ("b", "outside"), exit_id="B")])
    got = {p["id"]: p for p in measure(d)["parts"]["means_of_egress_door"]}
    assert _why(got["ab"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="ab")
    # a story whose routes aren't measured (no exit marked): not known
    d = _office(swings_into="c")
    del d["doors"][1]["exit_kind"], d["doors"][1]["exit_id"]
    assert _why(_parts(d)["d"], "moe_door_swings_with_egress").startswith("the story's routes aren't measured")
    # a door the routes can't place (no plan): not known
    d = _office(swings_into="c")
    del d["doors"][0]["plan"]
    assert _why(_parts(d)["d"], "moe_door_swings_with_egress") == STOPS["door_not_on_routes"].format(name="d")



def test_egress_direction_is_known_only_where_travel_can_cross_the_door_one_way_alone():
    """Review rounds 1 and 2 of group 6b: a door from a room with its own exit onto a corridor may be crossed by the
    corridor's occupants into the room unless the room is stated end-only (a pass-through room, or one whose use,
    lockable or pass_through isn't given), so which way egress goes through it isn't known; a horizontal exit is used
    both ways; a door to outside leads outside (whether an occupied patio's occupants come in through it, 1004.7, is
    the swing rule's own condition on the building's fact)."""
    d = _office(swings_into="c")
    d["rooms"][0].update(lockable=False, pass_through=True)
    d["doors"].append(door("y", (-0.25, 7.5), (0, 1), ("r", "outside"), exit_id="B"))
    got = _parts(d)["d"]
    assert _why(got, "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="d")
    # round 2: a room whose crossing isn't stated (a lobby, its pass_through, lockable or use left out)
    for key in ("pass_through", "lockable", "use"):
        lobby = copy.deepcopy(d)
        lobby["rooms"][0].update(use="lobby", lockable=False)
        del lobby["rooms"][0]["pass_through"]
        if key != "pass_through":
            lobby["rooms"][0].pop(key)
        assert _why(_parts(lobby)["d"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(
            name="d"), key
    # stated end-only (lockable false, pass_through false): one way, out of the room
    shut = copy.deepcopy(d)
    shut["rooms"][0].update(use="other", lockable=False, pass_through=False)
    assert _parts(shut)["d"]["measures"]["moe_door_swings_with_egress"] is True
    # round 2: a horizontal exit is used both ways
    two = description([room("a", rect(0, 0, 10, 10), use="other", lockable=False, pass_through=False),
                       room("b", rect(10.5, 0, 20, 10), use="other", lockable=False, pass_through=False)],
                      [door("hx", (10.25, 5), (0, 1), ("a", "b"), exit_id="b", kind="horizontal_exit",
                            swings_into="b"),
                       door("xa", (-0.25, 5), (0, 1), ("a", "outside"), exit_id="A"),
                       door("xb", (20.25, 5), (0, 1), ("b", "outside"), exit_id="B")])
    got = {p["id"]: p for p in measure(two)["parts"]["means_of_egress_door"]}
    assert _why(got["hx"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="hx")
    # round 4: a door to outside that isn't an exit leads out only as an exit's own way out: a room's patio door, or an
    # exterior balcony's door back into the corridor (egress comes in through it), is not known
    patio = _office()
    patio["doors"].append(door("p", (10, -0.25), (1, 0), ("r", "outside"), swings_into="outside"))
    assert _why(_parts(patio)["p"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="p")
    balcony = _office()
    balcony["doors"].append(door("b", (30.25, 19.5), (0, 1), ("c", "outside"), swings_into="outside"))
    assert _why(_parts(balcony)["b"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="b")
    stair = description([room("c", rect(0, 0, 20, 8)), room("s", rect(20.5, 0, 30, 8), use="other", lockable=False,
                                                              pass_through=False)],
                        [door("e", (20.25, 4), (0, 1), ("c", "s"), exit_id="s", kind="exit_enclosure"),
                         door("so", (30.25, 4), (0, 1), ("s", "outside"), swings_into="outside")])
    # rounds 5 and 6: even a stair's own unmarked door to outside may be an exterior walkway's way into the stair, on
    # any story (the model may hold only some of the building's stories): not known, on the lowest level too
    for levels in (None, [{"id": "L1", "name": "Third floor", "elevation": 20}],
                   [{"id": "L0", "name": "Level 0", "elevation": -10}, {"id": "L1", "name": "Level 1", "elevation": 0}]):
        d = copy.deepcopy(stair)
        if levels:
            d["levels"] = levels
        got = {p["id"]: p for p in measure(d)["parts"]["means_of_egress_door"]}
        assert _why(got["so"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="so"), levels
    # marked an exterior exit door at discharge, it leads out
    marked = copy.deepcopy(stair)
    marked["doors"][1].update(exit_kind="exterior_at_discharge", exit_id="OUT")
    got = {p["id"]: p for p in measure(marked)["parts"]["means_of_egress_door"]}
    assert got["so"]["measures"]["moe_door_swings_with_egress"] is True


def test_only_an_exterior_exit_door_at_discharge_surely_leads_outside():
    """Review round 3 of group 6b: a stair's door onto an occupiable roof, marked an exit enclosure's door, carries the
    roof's occupants into the stair (1004.7): which way egress goes through it isn't known; an exterior door at the
    level of exit discharge leads outside."""
    d = description([room("r", rect(0, 0, 10, 10), use="other", lockable=False, pass_through=False),
                     room("s", rect(10.5, 0, 20, 10), use="other", lockable=False, pass_through=False)],
                    [door("d", (10.25, 5), (0, 1), ("r", "s"), exit_id="s", kind="exit_enclosure", swings_into="s"),
                     door("rf", (15, 10.25), (1, 0), ("s", "outside"), exit_id="s", kind="exit_enclosure",
                          swings_into="outside")])
    got = {p["id"]: p for p in measure(d)["parts"]["means_of_egress_door"]}
    assert _why(got["rf"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="rf")
    d = _office()
    d["doors"][1]["swings_into"] = "outside"
    assert _parts(d)["x"]["measures"]["moe_door_swings_with_egress"] is True


def test_a_stairs_unmarked_outside_door_never_makes_its_lobby_door_one_way():
    """Review round 7 of group 6b: a stair whose only door to outside isn't marked an exterior exit door at discharge
    may not discharge there (it may be a patio's or walkway's way in), so the lobby's door into the stair may be its
    discharge (1028.1): not known; marked, the lobby door leads into the stair."""
    d = description([room("L", rect(0, 0, 20, 10), use="lobby", lockable=False, pass_through=True),
                     room("S", rect(20.5, 0, 30, 10), use="other", lockable=False, pass_through=False)],
                    [door("FD", (10, -0.25), (1, 0), ("L", "outside"), exit_id="OUT"),
                     door("E", (20.25, 5), (0, 1), ("L", "S"), exit_id="S", kind="exit_enclosure", swings_into="S"),
                     door("SO", (30.25, 5), (0, 1), ("S", "outside"), swings_into="S")])
    got = {p["id"]: p for p in measure(d)["parts"]["means_of_egress_door"]}
    assert _why(got["E"], "moe_door_swings_with_egress") == STOPS["egress_side_unclear"].format(name="E")
    d["doors"][2].update(exit_kind="exterior_at_discharge", exit_id="OUT2")
    got = {p["id"]: p for p in measure(d)["parts"]["means_of_egress_door"]}
    assert got["E"]["measures"]["moe_door_swings_with_egress"] is True


# ---- section group 6e (2026-11-26): what latches or locks each door (1010.2.8) -------------------------------------

def test_a_doors_latch_and_panic_hardware_from_its_stated_hardware():
    """panic: latched, by panic or fire exit hardware only; panic_electric: that, and an electric lock it releases
    (review round 1 of group 6e: told apart, since exception 2 allows the lock only in Groups A and E); latch: latched
    by something else, whether electrically not asked; none: neither."""
    for hw, latched, panic, electric in (("panic", True, True, False), ("panic_electric", True, True, True),
                                         ("latch", True, False, None), ("none", False, False, False)):
        got = _parts(_office(hardware=hw))["d"]
        m = got["measures"]
        assert m["moe_door_latched"] is latched and m["moe_door_panic_hardware"] is panic, hw
        if electric is None:
            assert "moe_door_electric_lock" not in m
            assert _why(got, "moe_door_electric_lock") == STOPS["door_electric_lock_not_asked"].format(name="d")
        else:
            assert m["moe_door_electric_lock"] is electric, hw


def test_hardware_not_given_or_not_read_leaves_both_unmeasured():
    """Never a guess: a door that doesn't say, or says something else, has neither measured (1010.2.8 then needs
    review, never a pass, on a swinging door in a group it asks)."""
    got = _parts(_office())["d"]
    for k in ("moe_door_latched", "moe_door_panic_hardware", "moe_door_electric_lock"):
        assert k not in got["measures"]
        assert _why(got, k) == STOPS["door_hardware_not_given"].format(name="d")
    for bad in ("Panic", "lock", "electric", True, 1, ["panic"]):
        got = _parts(_office(hardware=bad))["d"]
        for k in ("moe_door_latched", "moe_door_panic_hardware", "moe_door_electric_lock"):
            assert k not in got["measures"], bad
            assert _why(got, k).startswith("the door d gives its hardware as "), bad


# --- whose egress passes through each door (routes/serves.py: the rooms the door's occupant load adds up) ----------

NONE_BETWEEN = {"stairs": [], "ramps": [], "alternating_tread_devices": [], "ships_ladders": [],
                "building": {"stories_above_grade_plane": 1}}


def _floor(**more):
    """One story, no stairs, ramps or ladders (so no other story's occupants): a corridor c 0 to 40 by 0 to 6, its
    exit A in its south wall (centre (15, -0.25)); two rooms off it, k1 0 to 20 by 6.5 to 26.5 and k2 20.5 to 40 by
    6.5 to 26.5 (doors at (10, 6.25), (30, 6.25)), and a closet cl 0 to 4 by 27 to 30 off k1 (door (2, 26.75))."""
    desc = description(
        [room("c", rect(0, 0, 40, 6)), room("k1", rect(0, 6.5, 20, 26.5), use="other", lockable=False),
         room("k2", rect(20.5, 6.5, 40, 26.5), use="other", lockable=False),
         room("cl", rect(0, 27, 4, 30), use="closet", lockable=True)],
        [door("x", (15, -0.25), (1, 0), ("c", "outside"), exit_id="A"),
         door("d1", (10, 6.25), (1, 0), ("k1", "c")), door("d2", (30, 6.25), (1, 0), ("k2", "c")),
         door("dc", (2, 26.75), (1, 0), ("cl", "k1"))])
    desc.update(NONE_BETWEEN)
    desc.update(more)
    return desc


def _through(part):
    got = part["more"].get("egress_through")
    return (sorted(got["may"]), sorted(got["must"])) if got else None


def test_each_door_is_given_the_rooms_whose_egress_passes_through_it():
    """By hand: k1's door carries k1 and the closet served through it (their only way out); k2's door k2; the
    closet's door the closet; the exit door every room (the corridor too, which holds no load of its own)."""
    got = _parts(_floor())
    assert _through(got["d1"]) == (["cl", "k1"], ["cl", "k1"])
    assert _through(got["d2"]) == (["k2"], ["k2"])
    assert _through(got["dc"]) == (["cl"], ["cl"])
    assert _through(got["x"]) == (["c", "cl", "k1", "k2"], ["c", "cl", "k1", "k2"])


def test_a_second_exit_leaves_the_rooms_that_may_pass_a_door_and_none_that_must():
    """Exit B at the corridor's east end (centre (40.25, 3)): every room may leave by A's door, none must."""
    desc = _floor()
    desc["doors"].append(door("y", (40.25, 3), (0, 1), ("c", "outside"), exit_id="B"))
    got = _parts(desc)
    assert _through(got["x"]) == (["c", "cl", "k1", "k2"], [])
    assert _through(got["d1"]) == (["cl", "k1"], ["cl", "k1"])


def test_a_door_between_two_rooms_lets_each_rooms_people_through_the_others_door():
    """A door between k1 and k2 (centre (20.25, 16)), whatever the rooms are stated to be (a person can walk through
    either): k2's occupants may leave through k1, so k1's door may carry k2 (and the corridor's, back round through
    k2), but no room must: k1 and the closet may leave through k2."""
    desc = _floor()
    desc["doors"].append(door("kk", (20.25, 16), (0, 1), ("k1", "k2")))
    got = _parts(desc)
    assert _through(got["d1"]) == (["c", "cl", "k1", "k2"], [])


def test_another_storys_occupants_may_pass_unless_no_stair_ramp_or_ladder_may_stand_on_the_story():
    """No stairs list (a stair may stand anywhere, routes._stair_points): every door may carry another story's
    occupants, so none is given its rooms; a ramp, alternating tread device or ship's ladder not ruled out, the same."""
    desc = _floor()
    del desc["stairs"]
    for d in _parts(desc).values():
        assert d["not_measured"]["moe_door_occupant_load"].startswith("another story's occupants may pass through")
        assert d["more"]["egress_through"]["other_levels"]["unplaced"] == [routes.WAY_WORDS["stair"]]
    desc = _floor()
    del desc["ramps"]
    for d in _parts(desc).values():
        why = _why(d, "moe_door_occupant_load")
        # GOD-19: only a ramp not ruled out brings them, so the reason names the tick that rules it out, and the rooms
        # by name; the stairs given and placed bring none here
        assert why.startswith("another story's") and "Gordium: This house has no ramps" in why, why
        assert d["more"]["egress_through"]["other_levels"]["placed"] == []


def test_a_stair_standing_in_a_room_brings_another_storys_occupants_through_the_doors_after_it():
    """A flight of stairs standing in k2 (its nosings over k2's floor, rising from 0 to 1.5 ft, to a platform): k2's
    door and the exit door may carry another story's occupants (not worked out); k1's door and the closet's carry
    this story's only."""
    desc = _floor(stairs=[{"id": "s", "nosings": [[[25, 10 + n, 0.5 * (n + 1)], [35, 10 + n, 0.5 * (n + 1)]]
                                                  for n in range(3)]}])
    # its top lands on a platform p, a story of its own at 1.5 ft (a flight stopping short of every floor isn't read)
    desc["levels"].append({"id": "P", "name": "Platform", "elevation": 1.5})
    desc["rooms"].append(room("p", rect(24, 11.5, 36, 13), use="other", level="P", floor_elevation=1.5))
    got = _parts(desc)
    for k in ("d2", "x"):
        assert _why(got[k], "moe_door_occupant_load").startswith("another story's occupants may pass"), k
        assert "k2" in _why(got[k], "moe_door_occupant_load")
    assert _through(got["d1"]) == (["cl", "k1"], ["cl", "k1"])


def test_a_story_with_a_room_not_read_or_an_unknown_space_gives_no_door_its_rooms():
    desc = _floor()
    desc["unknown_spaces"] = [{"id": "u", "name": "void", "level": "L1", "outline": [[50, 50], [51, 50], [51, 51]]}]
    got = _parts(desc)
    assert all("egress_through" not in d["more"] and "void" in _why(d, "moe_door_occupant_load")
               for d in got.values())


def _two_stories():
    """Two stories, 10 ft apart, each a corridor c 0 to 40 by 0 to 6 with a room k 0 to 20 by 6.5 to 26.5 off it
    (door at (10, 6.25)) and a stair enclosure s 30 to 40 by -10.5 to -0.5 entered from the corridor (an exit door at
    (35, -0.25)); on Level 1 the stair's own door to outside (35, -10.75), and an exit door at the corridor's west end
    (-0.25, 3). One flight stands in Level 1's enclosure, rising from 0 to 10 ft."""
    rooms, doors = [], []
    for lv, z in (("L1", 0), ("L2", 10)):
        rooms += [room(f"c{lv}", rect(0, 0, 40, 6), level=lv, floor_elevation=z),
                  room(f"k{lv}", rect(0, 6.5, 20, 26.5), use="other", lockable=False, level=lv, floor_elevation=z),
                  room(f"s{lv}", rect(30, -10.5, 40, -0.5), use="other", lockable=False, level=lv, floor_elevation=z)]
        doors += [door(f"d{lv}", (10, 6.25), (1, 0), (f"k{lv}", f"c{lv}"), level=lv),
                  door(f"e{lv}", (35, -0.25), (1, 0), (f"c{lv}", f"s{lv}"), exit_id=f"s{lv}", kind="exit_enclosure",
                       level=lv)]
    doors += [door("out", (35, -10.75), (1, 0), ("sL1", "outside"), exit_id="O", level="L1"),
              door("w", (-0.25, 3), (0, 1), ("cL1", "outside"), exit_id="W", level="L1")]
    desc = description(rooms, doors)
    desc["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}]
    desc.update(NONE_BETWEEN)
    desc["building"] = {"stories_above_grade_plane": 2}
    desc["stairs"] = [{"id": "st", "nosings": [[[31, -10 + 0.5 * n, 0.625 * (n + 1)], [34, -10 + 0.5 * n, 0.625 * (n + 1)]]
                                               for n in range(16)]}]                # in sL1, its last nosing at 10 ft
    return desc


def test_an_upper_storys_doors_carry_its_own_rooms_and_a_stairs_discharge_door_another_storys():
    """Level 2: its room's door carries the room; the door into the stair carries the room and the corridor (the stair's
    own occupants are already in the exit). Level 1: the stair's door outside carries Level 2's occupants coming down
    it, so its load isn't worked out from Level 1's rooms; Level 1's room door carries its room."""
    got = _parts(_two_stories())
    assert _through(got["dL2"]) == (["kL2"], ["kL2"])
    assert _through(got["eL2"]) == (["cL2", "kL2"], ["cL2", "kL2"])
    assert _through(got["dL1"]) == (["kL1"], ["kL1"])
    assert _through(got["eL1"]) == (["cL1", "kL1"], [])            # or out by the west door
    assert _through(got["w"]) == (["cL1", "kL1"], [])
    assert _why(got["out"], "moe_door_occupant_load").startswith("another story's occupants may pass through the door")


def test_a_stair_that_may_discharge_through_the_corridor_brings_another_storys_occupants_through_its_doors():
    """Review round 1 (PR #329): _two_stories with no door of the stair's own to outside on Level 1. Level 2's
    occupants come down the stair and out through its door into the corridor (1028.1's discharge through it) and out
    the west door: neither load is Level 1's rooms' alone (both were, 40 where 80 come through)."""
    desc = _two_stories()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "out"]
    got = _parts(desc)
    for k in ("eL1", "w"):
        assert _why(got[k], "moe_door_occupant_load").startswith("another story's occupants may pass"), k
    assert _through(got["dL1"]) == (["kL1"], ["kL1"])


def test_a_room_reached_only_through_another_room_is_carried_by_both_doors():
    """Review round 1 (PR #329): k3, 0 to 20 by 27 to 47, opening only into k1 (door (10, 26.75)), whatever k1 is
    stated to be: its occupants pass k3's door and k1's (k1's carries k1, the closet and k3, every one of them must);
    once dropped as a room with no way out, k3's door read 0."""
    desc = _floor()
    desc["rooms"].append(room("k3", rect(5, 27, 20, 47), use="other", lockable=False))
    desc["doors"].append(door("d3", (12, 26.75), (1, 0), ("k3", "k1")))
    got = _parts(desc)
    assert _through(got["d3"]) == (["k3"], ["k3"])
    assert _through(got["d1"]) == (["cl", "k1", "k3"], ["cl", "k1", "k3"])


def test_rooms_with_no_way_out_at_all_leave_their_doors_unmeasured():
    """No exit on the story's side of these rooms (k1 cut off: its door to the corridor taken out): k1's closet door
    joins rooms with no way out, so it isn't measured (never a load of 0)."""
    desc = _floor()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "d1"]
    got = _parts(desc)
    assert _why(got["dc"], "moe_door_occupant_load").startswith("the door dc joins rooms with no way out at all")


def test_a_rooms_door_to_outside_that_isnt_an_exit_is_said():
    """A door from k2 to outside not marked an exit (a patio's, say, centre (40.25, 16)): k2 is among the rooms an
    outdoor area's occupants may come in through, for the checker (1004.7)."""
    desc = _floor()
    desc["doors"].append(door("bal", (40.25, 16), (0, 1), ("k2", "outside")))
    got = _parts(desc)
    assert got["d2"]["more"]["egress_through"]["outside"] == ["k2"]
    assert got["x"]["more"]["egress_through"]["outside"] == ["k2"]
    assert got["d1"]["more"]["egress_through"]["outside"] == []


# --- review round 2 (PR #329) ---------------------------------------------------------------------------------------

def test_a_stairs_door_to_outside_naming_the_stair_is_a_way_out_of_it():
    """The format lets an exterior exit door name the exit it serves: _two_stories' door out of the stair naming the
    stair (exit_id sL1) is still the way out of it, carrying Level 2's occupants (it read 0)."""
    desc = _two_stories()
    next(d for d in desc["doors"] if d["id"] == "out")["exit_id"] = "sL1"
    got = _parts(desc)
    assert _why(got["out"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def test_an_exit_open_to_a_room_by_a_passage_may_discharge_through_it():
    """_two_stories with a lobby LB (40 to 50 by -10.5 to -0.5) open to the stair by a passage on x 40, its own exit
    door F (50.25, -5): Level 2's occupants may come down and out through the lobby, so F carries another story's."""
    desc = _two_stories()
    desc["rooms"].append(room("LB", rect(40, -10.5, 50, -0.5), use="other", lockable=False, level="L1",
                              floor_elevation=0))
    desc["doors"].append(door("F", (50.25, -5), (0, 1), ("LB", "outside"), exit_id="F", level="L1"))
    desc["passages"] = [{"rooms": ["sL1", "LB"], "line": [[40, -10.5], [40, -0.5]]}]
    got = _parts(desc)
    assert _why(got["F"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def test_a_balcony_door_on_a_story_a_flight_reaches_may_be_a_discharge():
    """_two_stories with an unmarked door from Level 2's room to outside (a balcony's). Round 2 read it as no
    discharge, Level 1's front door being marked; the confirming skeptic of round 4 showed marks can't tell it from a
    front door above a walk-out basement's marked one, so a story a flight reaches with a door to outside may be a
    stair's discharge whatever is marked lower down: Level 2's doors after the stair carry another story's occupants
    (not worked out, a review), and the stair's door out on Level 1 still carries Level 2's."""
    desc = _two_stories()
    desc["doors"].append(door("bal", (20.25, 16), (0, 1), ("kL2", "outside"), level="L2"))
    got = _parts(desc)
    for k in ("dL2", "eL2"):
        assert _why(got[k], "moe_door_occupant_load").startswith("another story's occupants may pass"), k
    assert _why(got["out"], "moe_door_occupant_load").startswith("another story's occupants may pass")
    assert _through(got["dL1"]) == (["kL1"], ["kL1"])


def test_a_balcony_door_on_a_story_no_flight_reaches_is_no_discharge_below_a_marked_exit():
    """A story with an unmarked door out that no flight reaches (Level 2 of _two_stories, its flight rising from a
    basement to Level 1 instead): no other story's occupants come to it, so a
    marked exit door lower down leaves it no discharge, and its room's door carries its own rooms."""
    desc = _two_stories()
    # the flight rises from a basement B (-10 ft, room b under its foot) to Level 1's stair room: Level 2 not reached
    desc["stairs"] = [{"id": "st", "nosings": [[[31, -10 + 0.5 * n, -10 + 0.625 * (n + 1)],
                                                [34, -10 + 0.5 * n, -10 + 0.625 * (n + 1)]] for n in range(16)]}]
    desc["levels"].append({"id": "B", "name": "B", "elevation": -10})
    desc["rooms"].append(room("b", rect(30, -10.5, 40, -0.5), use="other", level="B", floor_elevation=-10))
    desc["doors"].append(door("bal", (20.25, 16), (0, 1), ("kL2", "outside"), level="L2"))
    got = _parts(desc)
    assert _through(got["dL2"]) == (["cL2", "kL2"], [])


def test_a_flight_arriving_over_no_room_of_its_level_leaves_every_door_unmeasured():
    """A flight rising to Level 2 whose top nosing lies over no Level 2 room (an opening to below left out of the
    hall's outline: Level 2's stair room 36 to 40 wide only, its door at x 38): where it arrives isn't known, so another
    story's occupants may pass any door."""
    desc = _two_stories()
    next(r for r in desc["rooms"] if r["id"] == "sL2")["floor"] = [list(q) for q in rect(36, -10.5, 40, -0.5)]
    next(d for d in desc["doors"] if d["id"] == "eL2")["plan"]["centre"] = [38, -0.25]
    got = _parts(desc)
    assert _why(got["dL2"], "moe_door_occupant_load").startswith("another story's occupants may pass")


# --- review round 3 (PR #329) ---------------------------------------------------------------------------------------

def test_an_unmarked_front_door_still_makes_the_lowest_story_a_stairs_discharge():
    """_two_stories with no stair door of its own outside and the west door not marked an exit: no door of the model is
    marked an exterior exit door at discharge, so the stair may discharge through Level 1's corridor and out the west
    door: both carry another story's occupants (they read Level 1's rooms alone)."""
    desc = _two_stories()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "out"]
    w = next(d for d in desc["doors"] if d["id"] == "w")
    w.pop("exit_kind"), w.pop("exit_id")
    got = _parts(desc)
    for k in ("w", "eL1"):
        assert _why(got[k], "moe_door_occupant_load").startswith("another story's occupants may pass"), k


def test_a_room_a_quarter_inch_above_a_flights_top_isnt_where_it_lands():
    """An open flight in Level 1's room k rising to Level 2, Level 2's room kL2 drawn 1/4 in above the top nosing (as
    rooms_holding_stairs counts a room under a nosing, within 1/16 in): where the flight arrives isn't known, so Level
    2's doors may carry another story's occupants."""
    desc = _two_stories()
    desc["stairs"] = [{"id": "open", "nosings": [[[2, 7 + 0.5 * n, 0.625 * (n + 1)], [5, 7 + 0.5 * n, 0.625 * (n + 1)]]
                                                 for n in range(16)]}]
    next(r for r in desc["rooms"] if r["id"] == "kL2")["floor_elevation"] = 10 + 0.25 / 12
    got = _parts(desc)
    assert _why(got["dL2"], "moe_door_occupant_load").startswith("another story's occupants may pass")


# --- review round 4 (PR #329) ---------------------------------------------------------------------------------------

def _unmarked_front():
    desc = _two_stories()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "out"]
    w = next(d for d in desc["doors"] if d["id"] == "w")
    w.pop("exit_kind"), w.pop("exit_id")
    return desc


@pytest.mark.parametrize("elsewhere", ["a second building at the same level", "an exit on the story above",
                                       "a mismarked inside door"])
def test_an_unmarked_front_door_is_a_discharge_whatever_is_marked_elsewhere_not_below(elsewhere):
    """Review round 4: _two_stories with the front door unmarked and the stair with no door of its own out; an exterior
    exit door at discharge marked elsewhere (a second building's at Level 1's elevation, one out of Level 2's
    corridor, or an inside door wrongly marked so): none is lower down, so Level 1 may still be the stair's discharge,
    and its corridor's doors carry Level 2's occupants (they read Level 1's rooms alone)."""
    desc = _unmarked_front()
    if elsewhere.startswith("a second"):
        desc["levels"].append({"id": "A0", "name": "A0", "elevation": 0})
        desc["rooms"].append(room("a0", rect(100, 0, 120, 10), use="other", lockable=False, level="A0",
                                  floor_elevation=0))
        desc["doors"].append(door("ax", (120.25, 5), (0, 1), ("a0", "outside"), exit_id="AA", level="A0"))
    elif elsewhere.startswith("an exit"):
        desc["doors"].append(door("up", (40.25, 3), (0, 1), ("cL2", "outside"), exit_id="UP", level="L2"))
    else:
        next(d for d in desc["doors"] if d["id"] == "dL1").update(exit_kind="exterior_at_discharge", exit_id="Z")
    got = _parts(desc)
    for k in ("w", "eL1"):
        assert _why(got[k], "moe_door_occupant_load").startswith("another story's occupants may pass"), (elsewhere, k)


# --- the confirming skeptic of round 4 (PR #329) --------------------------------------------------------------------

@pytest.mark.parametrize("below", ["a walk-out basement the stair never reaches", "a second building down the slope"])
def test_a_marked_exit_lower_down_the_stair_never_reaches_never_hides_the_front_door(below):
    """_unmarked_front with an exterior exit door at discharge marked on a story lower down that the stair (Level 1
    to Level 2) never reaches: a walk-out basement B at -10 ft, or a second building's story at -4 ft. Level 2's
    occupants still come down to Level 1 and out its corridor: its doors carry another story's occupants (round 4's
    code read Level 1's rooms alone, about 26.7 where about 53 pass: a false pass of 1010.1.2.1)."""
    desc = _unmarked_front()
    z = -10 if below.startswith("a walk-out") else -4
    desc["levels"].append({"id": "B", "name": "B", "elevation": z})
    x0 = 0 if below.startswith("a walk-out") else 100
    desc["rooms"].append(room("b", rect(x0, 0, x0 + 20, 10), use="other", lockable=False, level="B",
                              floor_elevation=z))
    desc["doors"].append(door("bx", (x0 + 20.25, 5), (0, 1), ("b", "outside"), exit_id="BX", level="B"))
    got = _parts(desc)
    for k in ("w", "eL1"):
        assert _why(got[k], "moe_door_occupant_load").startswith("another story's occupants may pass"), (below, k)


def test_a_flight_arriving_just_under_a_raised_rooms_floor_leaves_every_door_unmeasured():
    """The confirming skeptic of round 4: Level 1's stair enclosure gone and its front door marked; a basement B at
    -10 ft whose open stair rises to a top nosing at 1.25 in, a quarter inch under Level 1's rooms drawn 1.5 in above
    their level (a raised slab). rooms_holding_stairs doesn't count the flight in a Level 1 room, and Level 1's level
    is more than 1 in from the nosing: where it arrives isn't known, so another story's occupants may pass the front
    door (it read Level 1's rooms alone)."""
    desc = _unmarked_front()
    desc["rooms"] = [r for r in desc["rooms"] if r["id"] != "sL1"]
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "eL1"]
    next(d for d in desc["doors"] if d["id"] == "w").update(exit_kind="exterior_at_discharge", exit_id="W")
    for r in desc["rooms"]:
        if r["level"] == "L1":
            r["floor_elevation"] = 1.5 / 12
    desc["levels"].append({"id": "B", "name": "B", "elevation": -10})
    desc["rooms"].append(room("b", rect(0, -12, 20, 30), use="other", lockable=False, level="B", floor_elevation=-10))
    desc["doors"].append(door("bx", (20.25, 5), (0, 1), ("b", "outside"), exit_id="BX", level="B"))
    nosings = [[[2, 1 + 0.25 * n, -10 + 0.625 * (n + 1)], [5, 1 + 0.25 * n, -10 + 0.625 * (n + 1)]] for n in range(16)]
    nosings[-1] = [[2, 4.75, 1.25 / 12], [5, 4.75, 1.25 / 12]]
    desc["stairs"] = [{"id": "bs", "nosings": nosings}]
    got = _parts(desc)
    assert _why(got["w"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def _foot_over_a_basement():
    """The second confirming skeptic of round 4: _unmarked_front with its flight moved to x 22 to 25 (its foot in no
    Level 1 room: a stairwell left out of the outlines), Level 2's stair room widened to hold its top, and a basement
    room b at -10 ft under the foot, with a marked exit door of its own."""
    desc = _unmarked_front()
    desc["stairs"] = [{"id": "st", "nosings": [[[22, -10 + 0.5 * n, 0.625 * (n + 1)], [25, -10 + 0.5 * n,
                                                 0.625 * (n + 1)]] for n in range(16)]}]
    next(r for r in desc["rooms"] if r["id"] == "sL2")["floor"] = [list(q) for q in rect(20, -10.5, 40, -0.5)]
    desc["levels"].append({"id": "B", "name": "B", "elevation": -10})
    desc["rooms"].append(room("b", rect(15, -12, 45, -0.5), use="other", lockable=False, level="B", floor_elevation=-10))
    desc["doors"].append(door("bx", (45.25, -6), (0, 1), ("b", "outside"), exit_id="BX", level="B"))
    return desc


def test_a_flights_foot_over_only_a_lower_storys_room_leaves_every_door_unmeasured():
    """Level 2's occupants come down the flight onto Level 1 and out the front door, but the room counted under the
    flight's foot was the basement's: Level 1 read as reached by no flight (its doors Level 1's rooms alone, about
    26.7 where about 53 pass). Where the foot stands over no room of the floor it starts from, where it arrives
    isn't known."""
    got = _parts(_foot_over_a_basement())
    for k in ("w", "eL1"):
        assert _why(got[k], "moe_door_occupant_load").startswith("another story's occupants may pass"), k


def test_a_flight_stopping_short_of_any_floor_leaves_every_door_unmeasured():
    """_two_stories with Level 2's front door added and the flight's last nosing (the floor edge at 10 ft) left out,
    so it stops at 9.375 ft: no level within 1 in and no flight going on from there, so where it arrives isn't known
    (Level 2's doors read Level 2's rooms alone)."""
    desc = _two_stories()
    desc["stairs"][0]["nosings"] = desc["stairs"][0]["nosings"][:15]
    desc["doors"].append(door("fr", (40.25, 3), (0, 1), ("cL2", "outside"), level="L2"))
    got = _parts(desc)
    assert _why(got["eL2"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def test_a_flight_from_a_landing_goes_on_from_the_flight_below():
    """Two flights, Level 1 to a landing at 5 ft and the landing to Level 2, both in the stair rooms: the first's head
    reaches no level but the second starts a riser above it, and the second's foot stands over Level 1's stair room
    (the landing is no room): both read, so Level 2's doors still carry their own rooms."""
    desc = _two_stories()
    st = desc["stairs"][0]["nosings"]
    desc["stairs"] = [{"id": "a", "nosings": st[:8]}, {"id": "b", "nosings": st[8:]}]
    got = _parts(desc)
    assert _through(got["dL2"]) == (["kL2"], ["kL2"])


def test_a_flight_topping_out_a_riser_under_a_rooms_floor_leaves_every_door_unmeasured():
    """Skeptic C of the arrival checks: _unmarked_front with Level 1's stair room gone, its flight to Level 2 standing
    in kL1 instead (kL1 with an exit of its own and no door to the corridor), the front door marked, Level 1's rooms
    drawn 3 in above their level, and a basement's open stair topping out 1.5 in under the corridor's floor (more
    than the 1 in a nosing may be under a floor), the kL1 flight's foot a riser above that top some 20 ft off. The
    basement flight steps up into the corridor, whose front door may carry the basement's occupants (it read the
    corridor alone)."""
    desc = _unmarked_front()
    desc["rooms"] = [r for r in desc["rooms"] if r["id"] != "sL1"]
    desc["doors"] = [d for d in desc["doors"] if d["id"] not in ("eL1", "dL1")]
    next(d for d in desc["doors"] if d["id"] == "w").update(exit_kind="exterior_at_discharge", exit_id="W")
    desc["doors"].append(door("kx", (-0.25, 16), (0, 1), ("kL1", "outside"), exit_id="KX", level="L1"))
    for r in desc["rooms"]:
        if r["level"] == "L1":
            r["floor_elevation"] = 0.25
    next(r for r in desc["rooms"] if r["id"] == "sL2")["floor"] = [list(q) for q in rect(0, 6.5, 40, 26.5)]
    next(r for r in desc["rooms"] if r["id"] == "kL2")["floor"] = [list(q) for q in rect(0, 27, 20, 47)]
    next(d for d in desc["doors"] if d["id"] == "dL2")["plan"]["centre"] = [10, 26.75]
    desc["stairs"] = [{"id": "up", "nosings": [[[2 + 0.5 * n, 10, 0.25 + 9.75 * (n + 1) / 16],
                                                [2 + 0.5 * n, 14, 0.25 + 9.75 * (n + 1) / 16]] for n in range(16)]}]
    desc["levels"].append({"id": "B", "name": "B", "elevation": -10})
    desc["rooms"].append(room("b", rect(0, -12, 30, 6), use="other", lockable=False, level="B", floor_elevation=-10))
    desc["doors"].append(door("bx", (30.25, -3), (0, 1), ("b", "outside"), exit_id="BX", level="B"))
    nosings = [[[25, 1 + 0.2 * n, -10 + 0.625 * (n + 1)], [28, 1 + 0.2 * n, -10 + 0.625 * (n + 1)]] for n in range(15)]
    nosings.append([[25, 4, 1.5 / 12], [28, 4, 1.5 / 12]])
    desc["stairs"].append({"id": "bs", "nosings": nosings})
    got = _parts(desc)
    assert _why(got["w"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def test_a_flight_far_off_in_plan_never_carries_on_from_one_stopping_short():
    """Skeptic C: the flight stopping short of any floor (9.375 ft) beside a second building's flight 100 ft away,
    from its own 10 ft floor to a 20 ft one in 4 in risers (its foot 11.5 in above that top): no landing joins them,
    so where the first arrives isn't known."""
    desc = _two_stories()
    desc["stairs"][0]["nosings"] = desc["stairs"][0]["nosings"][:15]
    desc["doors"].append(door("fr", (40.25, 3), (0, 1), ("cL2", "outside"), level="L2"))
    desc["levels"] += [{"id": "F", "name": "F", "elevation": 10}, {"id": "T", "name": "T", "elevation": 20}]
    desc["rooms"] += [room("far", rect(100, 0, 120, 40), use="other", level="F", floor_elevation=10),
                      room("farT", rect(100, 0, 120, 40), use="other", level="T", floor_elevation=20)]
    desc["stairs"].append({"id": "far", "nosings": [[[102, 2 + 0.5 * n, 10 + (n + 1) / 3], [105, 2 + 0.5 * n,
                                                     10 + (n + 1) / 3]] for n in range(30)]})
    got = _parts(desc)
    assert _why(got["eL2"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def test_two_steps_down_to_a_sunken_room_and_up_to_a_stage_leave_the_doors_measured():
    """Skeptic C: east of the corridor's rooms, two steps down from a room at the level into a room sunk 14 in below
    the only level (the foot over that room, within a riser), and steps up from another to a stage room raised 1.5 ft
    (the top landing on the stage's floor): both read, so a door away from them still carries its own rooms."""
    desc = _floor(stairs=[{"id": "down", "nosings": [[[42, 10, -7 / 12], [50, 10, -7 / 12]], [[42, 11, 0], [50, 11, 0]]]},
                          {"id": "up", "nosings": [[[42, 19 + n, 0.5 * (n + 1)], [50, 19 + n, 0.5 * (n + 1)]]
                                                   for n in range(3)]}])
    desc["rooms"] += [room("pit", rect(41, 9, 52, 10.8), use="other", floor_elevation=-14 / 12),
                      room("top", rect(41, 10.8, 52, 13), use="other"),
                      room("foyer", rect(41, 17, 52, 20.5), use="other"),
                      room("stage", rect(41, 20.5, 52, 23), use="other", floor_elevation=1.5)]
    from model_measurement.routes import _flight_lands_unroomed
    assert _flight_lands_unroomed(desc) is False
    got = _parts(desc)
    assert _through(got["d1"]) == (["cl", "k1"], ["cl", "k1"])


def test_a_landing_beside_a_split_level_room_leaves_every_door_unmeasured():
    """Skeptic D of the arrival checks: a flight from Level 1 to a 5 ft landing and one on from it to Level 2, and a
    room m on Level 1 drawn 5 ft up (a base offset, not a level of its own) beside the landing, which its outline
    doesn't cover, with an exit door of its own: people may step from the landing into m, so m's door may carry
    another story's occupants (it read m alone)."""
    rooms = [room("h1", rect(0, 0, 20, 8), use="other", level="L1", floor_elevation=0),
             room("m", rect(0, 8.5, 20, 20), use="other", level="L1", floor_elevation=5),
             room("h2", rect(0, 0, 20, 20), use="other", level="L2", floor_elevation=10)]
    doors = [door("hx", (-0.25, 4), (0, 1), ("h1", "outside"), exit_id="HX", level="L1"),
             door("mx", (-0.25, 14), (0, 1), ("m", "outside"), level="L1"),
             door("h2x", (-0.25, 14), (0, 1), ("h2", "outside"), exit_id="H2", level="L2")]
    desc = description(rooms, doors)
    desc["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}]
    desc.update(NONE_BETWEEN)
    desc["building"] = {"stories_above_grade_plane": 2}
    a = [[[2, 2 + 0.5 * n, 0.625 * (n + 1)], [5, 2 + 0.5 * n, 0.625 * (n + 1)]] for n in range(8)]
    b = [[[7, 5.5 - 0.5 * n, 5 + 0.625 * (n + 1)], [10, 5.5 - 0.5 * n, 5 + 0.625 * (n + 1)]] for n in range(8)]
    desc["stairs"] = [{"id": "A", "nosings": a}, {"id": "B", "nosings": b}]
    got = _parts(desc)
    assert _why(got["mx"], "moe_door_occupant_load").startswith("another story's occupants may pass")


@pytest.mark.parametrize("datum", [5.0, 5.05, 4.95])
def test_a_datum_level_a_flight_passes_never_loses_the_door_loads(datum):
    """Skeptic D: a level marked not a story (a plate height) at about a nosing's height, mid-flight, is no floor the
    flight lands on: Level 2's room door still carries its room."""
    desc = _two_stories()
    desc["all_levels"] = [dict(x) for x in desc["levels"]]
    desc["all_levels"].append({"id": "TOP", "name": "T.O. Plate", "elevation": datum, "not_a_story": True})
    assert _through(_parts(desc)["dL2"]) == (["kL2"], ["kL2"])


def test_a_room_off_a_wide_landing_near_the_next_flights_foot_leaves_every_door_unmeasured():
    """Skeptic E of the arrival checks: a U stair, 4 ft flights and a 4 ft well, flight A to a 5 ft landing and B back
    from it to Level 2, and a mezzanine m drawn on Level 1 at 5 ft off the landing's far end: 8.6 ft from A's top but
    1.6 ft from B's foot, so measured from the top alone it escaped; people may step from the landing into m, whose
    door then may carry Level 2's occupants (it read m alone)."""
    rooms = [room("h1", rect(-0.5, -1, 12.25, 8), use="other", level="L1", floor_elevation=0),
             room("m", rect(12.5, 5, 25, 15), use="other", level="L1", floor_elevation=5),
             room("h2", rect(-1, -1, 40, 40), use="other", level="L2", floor_elevation=10)]
    doors = [door("hx", (-0.75, 4), (0, 1), ("h1", "outside"), exit_id="HX", level="L1"),
             door("mx", (25.25, 10), (0, 1), ("m", "outside"), exit_id="MX", level="L1"),
             door("h2x", (-1.25, 14), (0, 1), ("h2", "outside"), exit_id="H2", level="L2")]
    desc = description(rooms, doors)
    desc["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}]
    desc.update(NONE_BETWEEN)
    desc["building"] = {"stories_above_grade_plane": 2}
    a = [[[0, 0.5 * n, 0.625 * (n + 1)], [4, 0.5 * n, 0.625 * (n + 1)]] for n in range(8)]
    b = [[[8, 3.5 - 0.5 * n, 5 + 0.625 * (n + 1)], [12, 3.5 - 0.5 * n, 5 + 0.625 * (n + 1)]] for n in range(8)]
    desc["stairs"] = [{"id": "A", "nosings": a}, {"id": "B", "nosings": b}]
    assert _why(_parts(desc)["mx"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def test_a_mezzanine_drawn_along_a_flights_side_is_no_room_the_flight_stands_over():
    """Skeptic F: skeptic E's U stair with the mezzanine m at the landing's height drawn along flight A's west side
    (its edge on A's nosing ends, its floor above them): it covered those nosing points in plan, so it was left out as
    the flights' own room, and its door read m alone. A room counts as one the flights stand over only at or below a
    nosing."""
    rooms = [room("h1", rect(0, -1, 12.25, 8), use="other", level="L1", floor_elevation=0),
             room("m", rect(-6, -2, 0, 3.4), use="other", level="L1", floor_elevation=5),
             room("h2", rect(-7, -3, 40, 40), use="other", level="L2", floor_elevation=10)]
    doors = [door("hx", (-0.25, 6), (0, 1), ("h1", "outside"), exit_id="HX", level="L1"),
             door("mx", (-6.25, 0), (0, 1), ("m", "outside"), exit_id="MX", level="L1"),
             door("h2x", (-7.25, 14), (0, 1), ("h2", "outside"), exit_id="H2", level="L2")]
    desc = description(rooms, doors)
    desc["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}]
    desc.update(NONE_BETWEEN)
    desc["building"] = {"stories_above_grade_plane": 2}
    a = [[[0, 0.5 * n, 0.625 * (n + 1)], [4, 0.5 * n, 0.625 * (n + 1)]] for n in range(8)]
    b = [[[8, 3.5 - 0.5 * n, 5 + 0.625 * (n + 1)], [12, 3.5 - 0.5 * n, 5 + 0.625 * (n + 1)]] for n in range(8)]
    desc["stairs"] = [{"id": "A", "nosings": a}, {"id": "B", "nosings": b}]
    assert _why(_parts(desc)["mx"], "moe_door_occupant_load").startswith("another story's occupants may pass")


def test_a_room_under_a_higher_one_at_a_nosings_end_is_no_room_the_flights_stand_over():
    """Skeptic G: skeptic F's U stair with a mezzanine p at the landing's height alongside flight B and a room m one
    6 in step down off the landing's end, the two meeting at B's foot's end: m covered that point but p is the room
    counted there, so m was left out and never counted a stair room either; its door read m alone."""
    rooms = [room("h1", rect(0, -1, 12, 8), use="other", level="L1", floor_elevation=0),
             room("p", rect(12, -1, 20, 3.5), use="other", level="L1", floor_elevation=5),
             room("m", rect(12, 3.5, 20, 9), use="other", level="L1", floor_elevation=4.5),
             room("h2", rect(-7, -3, 40, 40), use="other", level="L2", floor_elevation=10)]
    doors = [door("hx", (-0.25, 6), (0, 1), ("h1", "outside"), exit_id="HX", level="L1"),
             door("px", (20.25, 1), (0, 1), ("p", "outside"), exit_id="PX", level="L1"),
             door("mx", (20.25, 6), (0, 1), ("m", "outside"), exit_id="MX", level="L1"),
             door("h2x", (-7.25, 14), (0, 1), ("h2", "outside"), exit_id="H2", level="L2")]
    desc = description(rooms, doors)
    desc["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}]
    desc.update(NONE_BETWEEN)
    desc["building"] = {"stories_above_grade_plane": 2}
    a = [[[0, 0.5 * n, 0.625 * (n + 1)], [4, 0.5 * n, 0.625 * (n + 1)]] for n in range(8)]
    b = [[[8, 3.5 - 0.5 * n, 5 + 0.625 * (n + 1)], [12, 3.5 - 0.5 * n, 5 + 0.625 * (n + 1)]] for n in range(8)]
    desc["stairs"] = [{"id": "A", "nosings": a}, {"id": "B", "nosings": b}]
    assert _why(_parts(desc)["mx"], "moe_door_occupant_load").startswith("another story's occupants may pass")


@pytest.mark.parametrize("use", ["Corridor", "corridor ", "CORRIDOR", 5])
def test_a_side_rooms_use_not_on_the_list_may_be_a_corridor(use):
    """Review of fix/room-fields-normalised: the side room's use was compared as typed, so a corridor marked
    "Corridor" or "corridor " (which the floor refuses) read as no corridor: moe_door_to_corridor False, and Table
    716.1(2)'s corridor-door row not applicable instead of needs review. A use none of the list's, as written, now
    leaves it unmeasured, as a use not given does: the row needs review, never not applicable."""
    from design_checker import code_scope
    from rule_format import parts as P
    from rule_format.rulebook import REPO, Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    rule = next(r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]
                if r["id"] == "general.bc_table_716_1_2__corridor_doors_rating")
    values, allowed = code_scope.building_measures({"occupancy_groups": ["R-2"]}), Context.for_jurisdiction(ny).allowed()

    def door_and_row(u):
        desc = _office(fire_rating="0 min")
        desc["rooms"][1]["use"] = u
        desc["rooms"][1]["fire_rating_hours"] = 0.5
        d = _parts(desc)["d"]
        return d, [r["outcome"] for r in P.rows(rule, {"means_of_egress_door": [d]}, values, allowed)]

    want, want_rows = door_and_row("corridor")
    assert want["measures"]["moe_door_to_corridor"] is True and want_rows == ["needs_review"]
    got, rows = door_and_row(use)
    assert "moe_door_to_corridor" not in got["measures"]
    assert _why(got, "moe_door_to_corridor") == STOPS["door_side_use_not_read"].format(name="d", room="c", got=use)
    assert rows == ["needs_review"], rows


# ---- GOD-19: the levels whose occupants may arrive (routes._arrivals), review round 1 ------------------------------

def _arrive(desc, ground={"flat": 0.0}):
    """The levels' arrivals, the ground stated flat at Level 1's floor (GOD-135: the one door-out story is the way in
    only where the ground shows it above grade plane)."""
    stairs = routes._stair_points(desc)
    return routes._arrivals(desc, stairs, [lv["id"] for lv in desc["levels"]], None, read(desc), ground)


def test_the_levels_a_flight_reaches_send_occupants_and_a_roomless_level_beyond_them_none():
    """_two_stories: the flight from Level 1 to Level 2. Level 1 hears from Level 2 above, none below; a roof level at
    20 ft, listed with no rooms and no flight reaching it, sends none (the twelve-unit building's Roof)."""
    desc = _two_stories()
    desc["all_levels"] = desc["levels"] + [{"id": "R", "name": "Roof", "elevation": 20}]
    got = _arrive(desc)
    assert got["L1"][:2] == ([["L2"]], [])
    assert got["L2"][:2] == ([], [["L1"]])


def test_a_level_with_rooms_is_never_left_out_by_the_flights_reach():
    """Review round 1, finding 2: Level 3 with rooms, its stair not drawn (only Level 1's flight given): it may send
    occupants down an exit enclosure all the same, so Level 1 hears from it."""
    desc = _two_stories()
    desc["levels"].append({"id": "L3", "name": "Level 3", "elevation": 20})
    desc["rooms"].append(room("kL3", rect(0, 6.5, 20, 26.5), use="other", lockable=False, level="L3",
                              floor_elevation=20))
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "L3"], None, read(desc), {"flat": 0.0})
    assert got["L1"][0] == [["L2"], ["L3"]]


def test_a_flight_above_every_listed_level_or_a_stated_count_beyond_them_brings_an_unlisted_level():
    """Review round 1, finding 3: the flight rising to 20 ft over levels at 0 and 10 (a floor not listed), or three
    stories stated with two listed: an unlisted level may send occupants (never left out)."""
    desc = _two_stories()
    desc["stairs"][0]["nosings"] = [[[31, -10 + 0.5 * n, 1.25 * (n + 1)], [34, -10 + 0.5 * n, 1.25 * (n + 1)]]
                                    for n in range(16)]
    assert any(routes.UNLISTED_LEVEL in g for g in _arrive(desc)["L1"][0])
    desc = _two_stories()
    desc["building"] = {"stories_above_grade_plane": 3}
    assert any(routes.UNLISTED_LEVEL in g for g in _arrive(desc)["L1"][0])


def test_levels_near_enough_to_be_one_story_are_one_group_and_a_level_at_the_same_height_counts_both_ways():
    """Review round 1, findings 4 and 7: levels at 0, 9 and 13 ft (the two upper ones under 7 ft 6 in apart: maybe one
    story, their loads added) are one group above the first; a level at the same height as the door's is said both
    above and below it."""
    assert routes._close(["a", "b"], {"a": (108.0, 108.0), "b": (156.0, 156.0)}) == [["a", "b"]]
    assert routes._close(["a", "b"], {"a": (0.0, 0.0), "b": (120.0, 120.0)}) == [["a"], ["b"]]
    # review round 2: split by the rooms' floors (a wing of Level b at 60 in), and a level whose floors aren't known
    # may be anyone's split level: all one group
    assert routes._close(["a", "b"], {"a": (0.0, 0.0), "b": (60.0, 120.0)}) == [["a", "b"]]
    assert routes._close(["a", "b", "c"], {"a": (0.0, 0.0), "b": (120.0, 120.0)}) == [["a", "b", "c"]]
    desc = _two_stories()
    desc["levels"][1]["elevation"] = 0
    got = _arrive(desc)
    assert got["L1"][3] == ["L2"]                          # one story with Level 1: beside it, always added


def test_a_ramp_drawn_but_not_placed_is_never_asked_with_the_no_ramps_tick():
    """Review round 1, finding 9: a ramp given (its list not empty) that the routes don't place: it may stand
    anywhere, said as drawn, never with the tick that says there is none."""
    desc = _floor()
    desc["ramps"] = [{"id": "rp"}]
    why = _why(_parts(desc)["d1"], "moe_door_occupant_load")
    assert "a ramp drawn" in why and "This house has no ramps" not in why, why


def test_one_stairway_is_flights_one_above_another_and_two_side_by_side_are_two_ways():
    """Review round 2, finding 1: the stair's door outside (_two_stories) is reached by one stairway (its flight in
    the stair room alone); a second flight standing beside it in the same room over the same height (a scissor stair,
    two stairs in a lobby) makes two ways, each story may come by its own."""
    from model_measurement.routes import stair_rooms
    assert stair_rooms.one_stairway([(0, 60), (60, 120)]) and not stair_rooms.one_stairway([(0, 120), (0, 120)])
    assert not stair_rooms.one_stairway([])
    got = _parts(_two_stories())
    assert got["out"]["more"]["egress_through"]["other_levels"]["one_way"] is True
    desc = _two_stories()
    desc["stairs"].append({"id": "st2", "nosings": [[[36, -10 + 0.5 * n, 0.625 * (n + 1)],
                                                     [39, -10 + 0.5 * n, 0.625 * (n + 1)]] for n in range(16)]})
    assert _parts(desc)["out"]["more"]["egress_through"]["other_levels"]["one_way"] is False


def test_a_basement_doesnt_stand_in_for_a_story_above_grade_plane_not_listed():
    """Review round 2, finding 2: a basement and two stories listed, three stories above grade plane stated: one story
    above isn't listed (the basement, below the way in, is none of the three), so an unlisted level may send occupants."""
    desc = _two_stories()
    desc["levels"].append({"id": "B", "name": "Basement", "elevation": -10})
    desc["rooms"].append(room("kB", rect(0, 6.5, 20, 26.5), use="other", lockable=False, level="B",
                              floor_elevation=-10))
    desc["building"] = {"stories_above_grade_plane": 3}
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "B"], None, read(desc), {"flat": 0.0})
    assert any(routes.UNLISTED_LEVEL in g for g in got["L1"][0] + got["L1"][1])
    desc["building"] = {"stories_above_grade_plane": 2}
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "B"], None, read(desc), {"flat": 0.0})
    assert all(routes.UNLISTED_LEVEL not in g for g in got["L1"][0] + got["L1"][1])   # (GOD-135: the ground says so)


def test_a_walk_out_basement_never_meets_the_stated_story_count_and_split_levels_read_the_levels_own_height():
    """Review round 3: the basement of the round-2 case with a door of its own to outside (a walk-out): two stories have
    doors out, so which is the way in isn't known and no level meets the stated count (three stated: an unlisted level
    may send occupants). Split levels take the level's own elevation into its floors (a level at 192 in whose rooms
    stand at 200 is within 90 in of one at 108), and two flights at one height are never one stairway."""
    from model_measurement.routes import stair_rooms
    desc = _two_stories()
    desc["levels"].append({"id": "B", "name": "Basement", "elevation": -10})
    desc["rooms"].append(room("kB", rect(0, 6.5, 20, 26.5), use="other", lockable=False, level="B",
                              floor_elevation=-10))
    desc["doors"].append(door("wo", (-0.25, 16), (0, 1), ("kB", "outside"), level="B"))
    desc["building"] = {"stories_above_grade_plane": 2}
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "B"], None, read(desc))
    assert any(routes.UNLISTED_LEVEL in g for g in got["L1"][0] + got["L1"][1])
    spans = {"L1": (108.0, 108.0), "L2": (192.0, 200.0)}
    assert routes._close(["L1", "L2"], spans) == [["L1", "L2"]]
    assert not stair_rooms.one_stairway([(60, 60), (60, 60)])


def test_a_split_level_near_the_doors_own_is_beside_it_never_above():
    """The live eval of #520, finding 2: levels at 0, 5 and 13.5 ft: Lb is within 7 ft 6 in of Level 1, so it is
    beside Level 1 (one story with it); Level 2 above."""
    desc = _two_stories()
    desc["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "Lb", "name": "Level b", "elevation": 5},
                      {"id": "L2", "name": "Level 2", "elevation": 13.5}]
    for r in desc["rooms"]:
        if r.get("level") == "L2":
            r["floor_elevation"] = 13.5
    desc["building"] = {"stories_above_grade_plane": 3}
    got = routes._arrivals(desc, [routes.ANYWHERE], ["L1", "L2"], None, read(desc))
    above, below, ways, beside = got["L1"]
    assert beside == ["Lb"] and all("Lb" not in g for g in above + below)


def test_a_stairs_own_door_out_carries_its_own_storys_people_who_may_enter_it():
    """The live eval of #520, finding 1: Level 1's room and corridor may walk into the stair (an exit) and out its own
    door, so that door's rooms are theirs too (on main the door was 'not worked out'; #520 read none of them)."""
    got = _parts(_two_stories())
    assert {"cL1", "kL1", "sL1"} <= set(got["out"]["more"]["egress_through"]["may"])


def test_a_stair_not_placed_is_named_with_the_tick_that_settles_it_wherever_it_may_stand():
    """The live re-check of #520, finding 3: the stairs not all given (no stairs list), every other way ruled out:
    every door's reason names Gordium: These are all the stairs, never only "a stair stands or may stand there"."""
    desc = _two_stories()
    del desc["stairs"]
    for d in _parts(desc).values():
        why = d["not_measured"].get("moe_door_occupant_load") or ""
        if why.startswith("another story's"):
            assert "Gordium: These are all the stairs" in why, why


def _walk_out_only():
    """GOD-135: the round-2 case with the only door to outside in the basement B (-10 ft, a walk-out): Level 1's west
    door opens onto a porch drawn as a room (p, use "other": not read as outdoors) and the stair's door out is gone.
    Three stories above grade plane stated, three levels listed: met only if the basement is a story above grade plane."""
    desc = _two_stories()
    desc["levels"].append({"id": "B", "name": "Basement", "elevation": -10})
    desc["rooms"].append(room("kB", rect(0, 6.5, 20, 26.5), use="other", lockable=False, level="B",
                              floor_elevation=-10))
    desc["rooms"].append(room("pL1", rect(-10, 0, -0.5, 6), use="other", lockable=False, level="L1",
                              floor_elevation=0))
    desc["doors"] = [d for d in desc["doors"] if d["id"] not in ("out", "w")]
    desc["doors"] += [door("w", (-0.25, 3), (0, 1), ("cL1", "pL1"), level="L1"),
                      door("wo", (-0.25, 16), (0, 1), ("kB", "outside"), level="B")]
    desc["building"] = {"stories_above_grade_plane": 3}  # (round 4: three, so the basement's being one decides it)
    return desc


def _unlisted(desc, ground, at="L1", stories=("L1", "L2", "B")):
    """Whether a level not drawn may send occupants to `at`: a level not listed, or (GOD-135, round 2) the stated
    count above a door-out story not shown above grade plane, said in its own words."""
    got = routes._arrivals(desc, routes._stair_points(desc), list(stories), None, read(desc), ground)
    said = [g for g in got[at][0] + got[at][1]]
    return any(routes.UNLISTED_LEVEL in g or routes.WAY_IN_UNPROVEN in g or routes.WAY_IN_BELOW in g
               or routes.WAY_IN_GROUND_REFUSED in g or routes.STORIES_SHORT in g or routes.STORIES_PENTHOUSE in g
               or routes.STORIES_FLOOR_UNREAD in g for g in said)   # (a story count short in #644's words too)


@pytest.mark.parametrize("ground", [None, {"none": "no ground stated"}, {"spots": [[0, 0, 0]]}, {"flat": 0.0}])
def test_a_walk_out_basement_with_the_only_door_out_never_meets_the_stated_story_count(ground):
    """GOD-135 (GOD-19's known limit): the basement's walk-out door is the only door to outside, so it was read as the
    way in, the basement counted a story above grade plane and the stated two met by it and Level 1, Level 2's people
    (or a third story's) left out. With no ground, spot grades, or flat ground at Level 1 (the basement 10 ft below
    it): the basement may be a basement, so no level meets the count, and an unlisted level may send occupants."""
    assert _unlisted(_walk_out_only(), ground)


def test_a_door_out_story_the_ground_or_a_stated_no_basements_shows_above_grade_is_the_way_in():
    """GOD-135: flat ground at the basement's own floor (-10 ft, its floor at grade, Level 1 10 ft above: BCNYS 202
    STORY ABOVE GRADE PLANE item 1) or 1 ft under it (its floor entirely above grade plane): a story above grade
    plane, the way in, so the three levels meet the three stated. The architect's "no basements" (has_none, taken) does
    too. Flat ground 6 ft under Level 1 with the door-out story's floor at it and the next floor only 5 ft up: not
    proven (item 1 needs more than 6 ft)."""
    desc = _walk_out_only()
    assert not _unlisted(desc, {"flat": -10.0}) and not _unlisted(desc, {"flat": -11.0})
    said = {**desc, "has_none": [{"kind": "basement", "source": "the architect, Setup"}]}
    from model_measurement.interior.has_none import read as has_none
    assert "basement" in has_none(said)[0]                # the claim taken beside the description
    assert not _unlisted(said, None)
    near = _walk_out_only()
    for lv in near["levels"]:
        if lv["id"] == "L1":
            lv["elevation"] = -5
    for r in near["rooms"]:
        if r.get("level") == "L1":
            r["floor_elevation"] = -5
    assert _unlisted(near, {"flat": -10.0})


def test_finished_ground_at_an_opening_above_the_flat_ground_never_proves_the_way_in():
    """Round 1 of the review: flat ground stated at the basement's floor (-10 ft), but an opening on Level 1 states the
    finished ground outside it at 0 ft: the ground disagrees (story_place's ground_disagrees), the basement may be
    buried, so it is never the way in. The words (#643's orchestrator review round 2) say the openings' ground refuses
    the flat ground stated, never to state the ground (it is stated); an opening's ground that can't be read, too.
    Spot grades stated that can't be read (no story outlines) say the stated ground doesn't show it."""
    desc = _walk_out_only()
    desc["openings"] = [{"id": "o1", "level": "L1", "ground_outside": 0}]
    assert _unlisted(desc, {"flat": -10.0})

    def said(d, ground):
        got = routes._arrivals(d, routes._stair_points(d), ["L1", "L2", "B"], None, read(d), ground)
        return got["L1"][0] + got["L1"][1]
    for d in (desc, {**desc, "openings": [{"id": "o1", "level": "L1", "ground_outside": "not a height"}]}):
        words = said(d, {"flat": -10.0})
        assert any(routes.WAY_IN_GROUND_REFUSED in g for g in words), words
        assert not any(routes.WAY_IN_UNPROVEN in g or routes.WAY_IN_BELOW in g for g in words), words
    words = said(_walk_out_only(), {"spots": [[0, 0, -10.5]]})
    assert any(routes.WAY_IN_BELOW in g for g in words) and not any(routes.WAY_IN_UNPROVEN in g for g in words)
    words = said(_walk_out_only(), {"none": "the ground is existing"})
    assert any(routes.WAY_IN_UNPROVEN in g for g in words)


def test_the_floor_next_above_is_the_next_storys_lowest_room_floor_never_its_levels_elevation():
    """Round 1: flat ground at the basement's floor (-10 ft); Level 1's level at -3 ft (7 ft up) but a sunken room on it
    at -5.5 ft, 4.5 ft up: item 1 ("more than 6 feet") isn't met, so the basement isn't the way in."""
    desc = _walk_out_only()
    for lv in desc["levels"]:
        if lv["id"] == "L1":
            lv["elevation"] = -3
    for r in desc["rooms"]:
        if r.get("level") == "L1":
            r["floor_elevation"] = -3
    desc["rooms"].append(room("sunk", rect(0, 27, 10, 35), use="other", lockable=False, level="L1",
                              floor_elevation=-5.5))
    assert _unlisted(desc, {"flat": -10.0})


def test_a_no_basements_given_as_a_reading_to_confirm_never_proves_the_way_in():
    """Round 1: the model's own reading of no basements, not yet confirmed (`reading` true), is no statement."""
    desc = {**_walk_out_only(), "has_none": [{"kind": "basement", "source": "the model", "reading": True}]}
    assert _unlisted(desc, None)


def test_a_story_not_listed_between_the_door_out_story_and_the_next_drawn_never_proves_it():
    """Round 2 of the review: Level 1 not drawn, the basement B (-10 ft, the only door out) and Level 2 (+10 ft) left,
    flat ground at -5 ft, two stories stated. Level 2 is 20 ft above B: a story not listed (the real Level 1 at 0 ft,
    5 ft above the ground) may stand between, so Level 2 is never the floor next above; B's own floor is under the
    ground, so B is no way in proven, and the stated two aren't met by B and Level 2."""
    desc = _walk_out_only()
    desc["levels"] = [lv for lv in desc["levels"] if lv["id"] != "L1"]
    desc["rooms"] = [r for r in desc["rooms"] if r.get("level") != "L1"]
    desc["doors"] = [d for d in desc["doors"] if d.get("level") != "L1"]
    desc["stairs"] = []
    desc["building"] = {"stories_above_grade_plane": 2}
    assert _unlisted(desc, {"flat": -5.0}, at="B", stories=("B", "L2"))


def test_a_door_out_story_not_shown_above_grade_says_what_settles_it():
    """Round 2: the walk-out house with no ground stated says the stated count above a door-out story that may be a
    basement, and what settles it (the ground, or no basements), never that a level isn't listed."""
    desc = _walk_out_only()
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "B"], None, read(desc), None)
    said = got["L1"][0] + got["L1"][1]
    assert any(routes.WAY_IN_UNPROVEN in g for g in said) and not any(routes.UNLISTED_LEVEL in g for g in said)


def test_a_room_on_a_higher_level_set_lower_is_the_floor_next_above():
    """Round 3 of the review: a room on Level 2 whose floor sits at -6 ft (lower than Level 1's 0 ft): the floor next
    above the basement is 4 ft over the flat ground at -10 ft, so the basement isn't proven above grade plane."""
    desc = _walk_out_only()
    desc["rooms"].append(room("low2", rect(0, 27, 10, 35), use="other", lockable=False, level="L2",
                              floor_elevation=-6))
    desc["building"] = {"stories_above_grade_plane": 3}
    assert _unlisted(desc, {"flat": -10.0})


def test_a_level_really_missing_is_said_so_even_where_the_way_in_isnt_proven():
    """Round 3: four stories stated over three listed, no ground: even with the basement trusted, a level is missing,
    so the words say a level isn't listed, never that the ground would settle it."""
    desc = _walk_out_only()
    desc["building"] = {"stories_above_grade_plane": 4}
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "B"], None, read(desc), None)
    said = got["L1"][0] + got["L1"][1]
    assert any(routes.UNLISTED_LEVEL in g for g in said) and not any(routes.WAY_IN_UNPROVEN in g for g in said)


def test_a_walk_out_basement_with_every_story_above_it_drawn_meets_the_count():
    """Round 4: the walk-out house with two stories stated: Level 1 and Level 2 are stories above grade plane whatever
    the basement is, so the count is met by them alone, with no ground and no "no basements" needed."""
    desc = _walk_out_only()
    desc["building"] = {"stories_above_grade_plane": 2}
    assert not _unlisted(desc, None) and not _unlisted(desc, {"flat": 0.0})


def test_ground_stated_that_doesnt_show_the_way_in_says_so_never_to_state_it():
    """Round 4: flat ground at Level 1 (the basement 10 ft under it): the words say the stated ground doesn't show the
    door-out story above grade plane, never that stating the ground would settle it."""
    desc = _walk_out_only()
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "B"], None, read(desc), {"flat": 0.0})
    said = got["L1"][0] + got["L1"][1]
    assert any(routes.WAY_IN_BELOW in g for g in said) and not any(routes.WAY_IN_UNPROVEN in g for g in said)


@pytest.mark.parametrize("extra", ["roof", "split"])
def test_the_stories_above_an_unproven_way_in_are_stories_never_a_roof_or_a_split_level(extra):
    """The focused review after round 4: three stories stated over the walk-out house; a Roof listed at 20 ft (no
    rooms), or a split level Bs at -6 ft (4 ft above the basement, a room on it): neither is a story above the
    basement, so Level 1 and Level 2 alone don't meet three, and a level not drawn may send occupants."""
    desc = _walk_out_only()
    if extra == "roof":
        desc["levels"].append({"id": "R", "name": "Roof", "elevation": 20})
    else:
        desc["levels"].append({"id": "Bs", "name": "Basement split", "elevation": -6})
        desc["rooms"].append(room("kBs", rect(0, 27, 20, 35), use="other", lockable=False, level="Bs",
                                  floor_elevation=-6))
    every = list(read(desc).stories)                     # a Story per level listed, as measure() gives (#644's review)
    assert _unlisted(desc, None, stories=every) and _unlisted(desc, {"flat": 0.0}, stories=every)


def _basement_and_roof(roof_in="levels"):
    """#643's orchestrator review round 1: the basement B alone (-10 ft, its walk-out door the only door to outside)
    and a Roof R at 0 ft with no rooms, listed in `levels` (a Story is made for it) or in all_levels alone; one story
    above grade plane stated."""
    desc = _walk_out_only()
    desc["levels"] = [lv for lv in desc["levels"] if lv["id"] == "B"]
    desc["rooms"] = [r for r in desc["rooms"] if r.get("level") == "B"]
    desc["doors"] = [d for d in desc["doors"] if d.get("level") == "B"]
    desc["stairs"] = []
    roof = {"id": "R", "name": "Roof", "elevation": 0}
    if roof_in == "levels":
        desc["levels"].append(roof)
    else:
        desc["all_levels"] = desc["levels"] + [roof]
    desc["building"] = {"stories_above_grade_plane": 1}
    return desc


@pytest.mark.parametrize("roof_in", ["levels", "all_levels"])
def test_a_roof_with_no_rooms_is_never_the_floor_next_above_the_way_in(roof_in):
    """#643's orchestrator review round 1 (P1, a false pass): flat ground at -7 ft, 3 ft above the basement's floor;
    the Roof 7 ft above the ground was read as the floor next above (BCNYS 202 item 1, "more than 6 feet"), so the
    basement was trusted as a story above grade plane and the stated one met by it. A level with no rooms read is no
    floor: the basement isn't shown above grade plane, and the words say the stated ground doesn't show it. With the
    ground 1 ft under its floor, the basement's floor is entirely above grade plane: no floor next above is needed."""
    desc = _basement_and_roof(roof_in)
    every = list(read(desc).stories)
    assert ("R" in every) is (roof_in == "levels")
    assert _unlisted(desc, {"flat": -7.0}, at="B", stories=every)
    got = routes._arrivals(desc, routes._stair_points(desc), every, None, read(desc), {"flat": -7.0})
    assert any(routes.WAY_IN_BELOW in g for g in got["B"][0] + got["B"][1])
    assert not _unlisted(desc, {"flat": -11.0}, at="B", stories=every)


def test_a_roof_listed_among_the_levels_makes_up_no_story_above_a_trusted_way_in():
    """#643's orchestrator review round 1: the walk-out house with flat ground 1 ft under the basement (its floor
    entirely above grade plane: the way in, trusted) and a Roof listed at 20 ft with no rooms; four stories stated.
    The basement, Level 1 and Level 2 are three stories: the Roof never makes up the fourth (levels were counted)."""
    desc = _walk_out_only()
    desc["levels"].append({"id": "R", "name": "Roof", "elevation": 20})
    desc["building"] = {"stories_above_grade_plane": 4}
    every = list(read(desc).stories)
    assert "R" in every
    assert _unlisted(desc, {"flat": -11.0}, stories=every)
    desc["building"] = {"stories_above_grade_plane": 3}
    assert not _unlisted(desc, {"flat": -11.0}, stories=every)


def _spots_all_round(desc, z):
    """Finished spot grades at `z` ft at the middle of every wall of every story's outline (read in inches; the spots
    in feet), each within story_place.SPOT_REACH of its wall, so story_place._plane reads a grade plane from them.
    The stories' outlines are given first where none are: one box round every room, on each level."""
    if not desc.get("story_outlines"):
        desc["story_outlines"] = [{"level": lv["id"], "outer": [list(p) for p in rect(-10.5, -11, 40.5, 27)],
                                   "inner": [list(p) for p in rect(-10.25, -10.75, 40.25, 26.75)]}
                                  for lv in desc["levels"]]
    spots = []
    for st in read(desc).stories.values():
        if not st.rooms or st.outer is None:
            continue
        shape = st.outer.buffer(0)
        for ring in [shape.exterior, *shape.interiors]:
            pts = list(ring.coords)
            for (ax, ay), (bx, by) in zip(pts, pts[1:]):
                spots.append([(ax + bx) / 24, (ay + by) / 24, z])
    return {"spots": spots}


def test_spot_grades_all_round_never_prove_the_way_in_and_say_the_ground_doesnt_show_it():
    """#643's orchestrator review round 1 (P2): spot grades all round the walk-out house at -10.5 ft, half a foot under
    the basement's floor: the grade plane read from them (Gordium's reading of the ground between spots) would put the
    basement entirely above it, but a reading is never a proof unseen (round 4), so the stated three aren't met; and
    since the ground was read, the words say the stated ground doesn't show it (WAY_IN_BELOW), never to state the
    ground (WAY_IN_UNPROVEN), which names no spot grades as a way to settle it."""
    from model_measurement.interior.read import Reader
    from model_measurement.routes import story_place
    desc = _walk_out_only()
    ground = _spots_all_round(desc, -10.5)
    plane, why = story_place._plane(ground, read(desc).stories, desc, Reader(desc["units"]))
    assert why is None and plane.get("reading") and plane["high"] < -10 * 12, why   # the reading branch is reached
    assert _unlisted(desc, ground)
    got = routes._arrivals(desc, routes._stair_points(desc), ["L1", "L2", "B"], None, read(desc), ground)
    said = got["L1"][0] + got["L1"][1]
    assert any(routes.WAY_IN_BELOW in g for g in said) and not any(routes.WAY_IN_UNPROVEN in g for g in said)
    assert "spot" not in routes.WAY_IN_UNPROVEN


def test_a_split_level_never_meets_the_stated_story_count_with_a_story_missing():
    """GOD-183: Level 1 (0 ft), a split level Level 1B (5 ft, rooms on it) and Level 2 (10 ft) listed, three stories
    above grade plane stated: the split level is one story with its neighbours (under 7 ft 6 in apart, _close), so
    the levels make fewer than three stories and a level not listed (a Level 3 not drawn) may send occupants. On
    main the three levels met the three stated, and Level 3's people were never brought to the doors below. Two
    stories stated with only Level 1 and Level 2 drawn (10 ft apart, two stories): met, as before."""
    desc = _two_stories()
    desc["levels"].append({"id": "L1B", "name": "Level 1B", "elevation": 5})
    desc["rooms"].append(room("kL1B", rect(0, 27, 20, 40), use="other", lockable=False, level="L1B",
                              floor_elevation=5))
    desc["building"] = {"stories_above_grade_plane": 3}
    got = _arrive(desc)
    said = got["L1"][0] + got["L1"][1] + got["L1"][3]
    assert any(routes.STORIES_SHORT in g for g in said) and not any(routes.UNLISTED_LEVEL in g for g in said)
    plain = _two_stories()
    got = _arrive(plain)
    assert all(routes.UNLISTED_LEVEL not in g for g in got["L1"][0] + got["L1"][1])


def test_a_roof_level_never_meets_the_stated_story_count():
    """GOD-183 (a skeptic of #643): Level 1, Level 2 and a Roof (20 ft, no rooms) listed, three stories stated: the
    roof is no story counted, so a level not listed may send occupants."""
    desc = _two_stories()
    desc["levels"].append({"id": "R", "name": "Roof", "elevation": 20})
    desc["building"] = {"stories_above_grade_plane": 3}
    floor = read(desc)
    got = routes._arrivals(desc, routes._stair_points(desc), floor.stories, None, floor)   # (as measure() calls it:
    said = got["L1"][0] + got["L1"][1] + got["L1"][3]   # a Story per level)
    assert any(routes.STORIES_SHORT in g for g in said) and not any(routes.UNLISTED_LEVEL in g for g in said)


def _said(got, lv="L1"):
    return [g for groups in got[lv][:2] for grp in groups for g in grp] + list(got[lv][3])


def _with_roof_room(**more):
    """_two_stories, three stories stated, and a Roof at 20 ft holding one room r on the stair's footprint."""
    desc = _two_stories()
    desc["levels"].append({"id": "R", "name": "Roof", "elevation": 20})
    desc["rooms"].append(room("rR", rect(30, -10.5, 40, -0.5), level="R", floor_elevation=20, **more))
    desc["building"] = {"stories_above_grade_plane": 3}
    return desc


def test_a_roof_holding_only_a_stair_room_is_no_story_met_with_the_stated_count():
    """#644's orchestrator review round 1: a stair penthouse on the roof (a flight from Level 2 up into the Roof's one
    room) is part of the story below (BCNYS 1511.2), so Level 1, Level 2 and the Roof make two stories, three stated:
    said short. Before, the roof's room made it a story and the count was met with a story missing."""
    desc = _with_roof_room(use="other")
    desc["stairs"].append({"id": "st2", "nosings": [[[31, -10 + 0.5 * n, 10 + 0.625 * (n + 1)],
                                                     [34, -10 + 0.5 * n, 10 + 0.625 * (n + 1)]] for n in range(16)]})
    said = _said(_arrive(desc))
    assert routes.STORIES_SHORT in said and routes.UNLISTED_LEVEL not in said, said


@pytest.mark.parametrize("use", [None, "corridor", "lobby", "workroom"])
def test_a_roof_room_not_shown_more_than_a_penthouse_never_meets_the_stated_count(use):
    """#644's orchestrator review round 1: the topmost level counts only once a room on it is shown more than a
    penthouse holds (1511.2.2): a room with no use, or a penthouse's own (a lobby, a corridor, a mechanical room),
    never shows it, so three stated with the roof's room the third: said, in the words that settle it."""
    said = _said(_arrive(_with_roof_room(use=use)))
    assert (routes.STORIES_SHORT if use else routes.STORIES_PENTHOUSE) in said, said
    assert routes.UNLISTED_LEVEL not in said


@pytest.mark.parametrize("more", [{"use": "kitchen"}, {"use": "toilet"}, {"use": "other"}, {"use": None, "sleeping": True},
                                  {"use": None, "function": "residential"}])
def test_a_roof_room_shown_more_than_a_penthouse_is_a_story(more):
    """A kitchen, a toilet, a plain room (Other, the stairs' rooms known), a sleeping room or a residential function:
    no penthouse holds one (1511.2.2), so the roof level is a story and three stated are met."""
    said = _said(_arrive(_with_roof_room(**more)))
    assert not any(w in said for w in (routes.STORIES_SHORT, routes.STORIES_PENTHOUSE, routes.UNLISTED_LEVEL)), said


def test_a_mechanical_function_or_an_unoccupied_room_never_shows_a_level_more_than_a_penthouse():
    """The function a storeroom and a mechanical room share reads no use here (a mechanical penthouse holds one), and
    a room stated unoccupied is none a penthouse can't hold."""
    for more in ({"use": None, "function": "accessory_storage_mechanical"}, {"use": "kitchen", "not_occupied": True}):
        assert routes.STORIES_PENTHOUSE in _said(_arrive(_with_roof_room(**more))), more


def test_a_two_story_split_level_house_meets_its_stated_count():
    """#644's orchestrator review round 1: Level 1 (0 ft), Level 1B (5 ft, a room on it) and Level 2 (10 ft), two
    stories stated: 0 and 10 ft are two stories whichever story Level 1B is part of, so no warning (once, _close's
    one group said a story may be missing on every side-split house). A truly short count still warns: three stated
    (test_a_split_level_never_meets_the_stated_story_count_with_a_story_missing), and Level 1B at 5 ft with Level 2
    at 8 ft (under 7 ft 6 in apart from Level 1B: still at most two)."""
    desc = _two_stories()
    desc["levels"].append({"id": "L1B", "name": "Level 1B", "elevation": 5})
    desc["rooms"].append(room("kL1B", rect(0, 27, 20, 40), use="other", level="L1B", floor_elevation=5))
    said = _said(_arrive(desc))
    assert not any(w in said for w in (routes.STORIES_SHORT, routes.STORIES_PENTHOUSE, routes.UNLISTED_LEVEL)), said
    assert routes._most_stories(["a", "b", "c"], {"a": (0, 0), "b": (60, 60), "c": (96, 96)}) == 2
    assert routes._most_stories(["a", "b", "c"], {"a": (0, 0), "b": (60, 60), "c": (120, 120)}) == 2
    assert routes._most_stories(["a", "b", "c"], {"a": (0, 0), "b": (60, 60), "c": (89, 89)}) == 1
    assert routes._most_stories(["a", "b"], {"a": (0, 30), "b": (100, 100)}) == 1   # (a sunken room: its top)


def test_a_level_whose_room_floor_is_not_read_is_said_so_never_a_roof_or_a_split_level():
    """#644's orchestrator review round 1: Level 2's second room's floor can't be read, so Level 2's floors aren't
    known (_floor_spans leaves it out) and two stated are met only by counting it its own story: said in its own
    words, never STORIES_SHORT's roof or split level."""
    desc = _two_stories()
    desc["rooms"] = [dict(r, use="kitchen") if r["id"] == "kL2" else r for r in desc["rooms"]]
    desc["rooms"].append(room("xL2", rect(0, 27, 20, 40), use="other", level="L2", floor_elevation="ten feet"))
    said = _said(_arrive(desc))
    assert routes.STORIES_FLOOR_UNREAD in said and routes.STORIES_SHORT not in said, said


def test_a_plain_room_shows_no_more_than_a_penthouse_where_the_stairs_rooms_are_not_known():
    """A room marked Other may be a stair's room: where no stairs list says which rooms hold flights, it never shows
    the roof level more than a penthouse (a kitchen still does)."""
    desc = _with_roof_room(use="other")
    del desc["stairs"]
    assert routes.STORIES_PENTHOUSE in _said(_arrive(desc))
    desc = _with_roof_room(use="kitchen")
    del desc["stairs"]
    assert routes.STORIES_PENTHOUSE not in _said(_arrive(desc))


def test_a_one_level_house_is_never_said_to_be_a_penthouse():
    """A penthouse stands on the roof of a story below it (1511.2): one level with rooms of no use stated, one story
    stated, is met."""
    desc = _two_stories()
    desc["levels"] = desc["levels"][:1]
    desc["rooms"] = [dict(r, use=None) for r in desc["rooms"] if r["level"] == "L1"]
    desc["doors"] = [d for d in desc["doors"] if d["level"] == "L1"]
    desc["stairs"] = []
    desc["building"] = {"stories_above_grade_plane": 1}
    said = _said(_arrive(desc))
    assert not any(w in said for w in (routes.STORIES_SHORT, routes.STORIES_PENTHOUSE, routes.UNLISTED_LEVEL)), said


NO_BASEMENTS = [{"kind": "basement", "source": "the architect, Setup"}]   # (has_none: the way in trusted)


def _roof_stair(desc):
    """A stair penthouse on the roof: Roof at 20 ft holding one room on the stair's footprint, a flight from Level 2
    up into it."""
    desc["levels"].append({"id": "R", "name": "Roof", "elevation": 20})
    desc["rooms"].append(room("rR", rect(30, -10.5, 40, -0.5), use="other", level="R", floor_elevation=20))
    desc["stairs"].append({"id": "st2", "nosings": [[[31, -10 + 0.5 * n, 10 + 0.625 * (n + 1)],
                                                     [34, -10 + 0.5 * n, 10 + 0.625 * (n + 1)]] for n in range(16)]})
    return desc


def _split(desc, at=5):
    desc["levels"].append({"id": "L1B", "name": "Level 1B", "elevation": at})
    desc["rooms"].append(room("kL1B", rect(0, 27, 20, 40), use="other", level="L1B", floor_elevation=at))
    return desc


def _unread_l2(desc):
    desc["rooms"] = [dict(r, use="kitchen") if r["id"] == "kL2" else r for r in desc["rooms"]]
    desc["rooms"].append(room("xL2", rect(0, 27, 20, 40), use="other", level="L2", floor_elevation="ten feet"))
    return desc


def _stated(desc, n):
    desc["building"] = {"stories_above_grade_plane": n}
    return desc


STORY_WORDS = ("STORIES_SHORT", "STORIES_PENTHOUSE", "STORIES_FLOOR_UNREAD", "UNLISTED_LEVEL", "WAY_IN_UNPROVEN",
               "WAY_IN_BELOW", "WAY_IN_GROUND_REFUSED")


@pytest.mark.parametrize("trusted", [True, False])
@pytest.mark.parametrize("make, trusted_says, unproven_says", [
    (lambda: _stated(_roof_stair(_two_stories()), 3), "STORIES_SHORT", "STORIES_SHORT"),
    (lambda: _with_roof_room(use=None), "STORIES_PENTHOUSE", "STORIES_PENTHOUSE"),
    (lambda: _with_roof_room(use="kitchen"), None, "WAY_IN_UNPROVEN"),
    (lambda: _split(_two_stories()), None, "WAY_IN_UNPROVEN"),
    (lambda: _stated(_split(_two_stories()), 3), "STORIES_SHORT", "STORIES_SHORT"),
    (lambda: _unread_l2(_two_stories()), "STORIES_FLOOR_UNREAD", "STORIES_FLOOR_UNREAD")])
def test_the_story_count_rules_hold_with_the_way_in_trusted_or_not(make, trusted_says, unproven_says, trusted):
    """#644 chained onto #643: a stair penthouse, a top level not shown more than a penthouse, split levels as the
    most stories they can make and a room floor not read are read the same with the way in trusted (the architect's
    "no basements") or not (no ground stated: GOD-135's unproven door-out story), which then says only its own words
    where trusting it would meet the count."""
    desc = make()
    if trusted:
        desc["has_none"] = NO_BASEMENTS
    got = routes._arrivals(desc, routes._stair_points(desc), [lv["id"] for lv in desc["levels"]], None, read(desc),
                           None)
    said = _said(got)
    want = trusted_says if trusted else unproven_says
    assert [w for w in STORY_WORDS if getattr(routes, w) in said] == ([want] if want else []), said


@pytest.mark.parametrize("make, want", [
    (lambda: _split(_walk_out_only()), "WAY_IN_UNPROVEN"),
    (lambda: _stated(_roof_stair(_walk_out_only()), 4), "STORIES_SHORT")])
def test_a_walk_out_basement_reads_split_levels_and_a_stair_penthouse_as_stories_never_levels(make, want):
    """The walk-out basement (the only door out, not shown above grade plane) under Level 1, Level 1B at 5 ft and
    Level 2, three stated: trusting the basement, its levels make three (Level 1B a split level of Level 1 or Level
    2), so the way in's own words, never that a level is missing (once _close's one group made it short). A stair
    penthouse on the roof, four stated: no story, so short whichever the basement is, never the way in's words."""
    desc = make()
    got = routes._arrivals(desc, routes._stair_points(desc), [lv["id"] for lv in desc["levels"]], None, read(desc),
                           None)
    said = _said(got)
    assert [w for w in STORY_WORDS if getattr(routes, w) in said] == [want], said


def test_a_split_level_of_the_walk_out_basement_is_no_story_above_it():
    """The walk-out basement at -10 ft, Level 1 at -5 ft (under 7 ft 6 in above it: a split level of the basement's
    story) and Level 2 at 10 ft, two stated, flat ground at the basement's floor (not proving it: the floor next above
    only 5 ft up): Level 1 may be the basement's own, so only Level 2 is surely above it: the way in's words."""
    desc = _stated(_walk_out_only(), 2)
    for lv in desc["levels"]:
        if lv["id"] == "L1":
            lv["elevation"] = -5
    for r in desc["rooms"]:
        if r.get("level") == "L1":
            r["floor_elevation"] = -5
    got = routes._arrivals(desc, routes._stair_points(desc), [lv["id"] for lv in desc["levels"]], None, read(desc),
                           {"flat": -10.0})
    said = _said(got)
    assert [w for w in STORY_WORDS if getattr(routes, w) in said] == ["WAY_IN_BELOW"], said


def test_a_walk_out_basement_whose_floor_is_not_read_proves_no_story_above_it():
    """The walk-out basement's room floor can't be read (it may stand near Level 1, which would then be its split
    level), two stated: no story above it is surely one of its own (_way_in_top: math.inf), so the way in's words,
    never the count met by Level 1 and Level 2."""
    desc = _stated(_walk_out_only(), 2)     # (Level 2's room a kitchen: shown more than a penthouse, the stairs'
    desc["rooms"] = [dict(r, use="kitchen") if r["id"] == "kL2" else r for r in desc["rooms"]]   # rooms unread)
    desc["rooms"].append(room("xB", rect(0, 27, 20, 40), use="other", level="B", floor_elevation="minus ten"))
    got = routes._arrivals(desc, routes._stair_points(desc), [lv["id"] for lv in desc["levels"]], None, read(desc),
                           None)
    said = _said(got)
    assert [w for w in STORY_WORDS if getattr(routes, w) in said] == ["WAY_IN_UNPROVEN"], said


@pytest.mark.parametrize("use", ["accessory_storage", "closet"])
def test_a_top_level_of_storage_or_closets_may_be_an_attic_never_a_story(use):
    """#644's orchestrator review round 2: storage under the roof is an attic, "the space between the ceiling framing
    of the top story and the underside of the roof" (BCNYS 202 ATTIC), no story: a roof room of Accessory storage or
    Closet never meets three stated."""
    said = _said(_arrive(_with_roof_room(use=use)))
    assert routes.STORIES_PENTHOUSE in said and routes.UNLISTED_LEVEL not in said, said


def test_a_storage_attic_over_one_story_never_meets_two_stated():
    """The round-2 probe: Level 1 at 0 ft and an Attic at 20 ft holding one storage room, Level 2 not drawn, two
    stated: the attic is no story shown, so a story may be missing (once met with no note)."""
    desc = _two_stories()
    desc["levels"] = [desc["levels"][0], {"id": "A", "name": "Attic", "elevation": 20}]
    desc["rooms"] = [r for r in desc["rooms"] if r["level"] == "L1"] + \
        [room("kA", rect(0, 6.5, 20, 26.5), use="accessory_storage", level="A", floor_elevation=20)]
    desc["doors"] = [d for d in desc["doors"] if d["level"] == "L1"]
    desc["stairs"] = []
    said = _said(_arrive(desc))
    assert routes.STORIES_PENTHOUSE in said, said


def test_the_penthouse_words_cite_each_uses_own_law():
    """#644's orchestrator review round 3: 1511.2.2 forbids storage in a penthouse, so storage or a closet is never
    cited to it; they are an attic's (202 ATTIC, Gordium's reading)."""
    words = routes.STORIES_PENTHOUSE
    assert "storage or a closet: 1511.2.2" not in words
    assert "a mechanical room: 1511.2.2" in words
    assert "storage or a closet under the roof: an attic, 202 ATTIC" in words
    assert set(routes.TOP_STORY_USES) == set(routes.USES) - set(routes.PENTHOUSE_USES) - set(routes.ATTIC_USES)
