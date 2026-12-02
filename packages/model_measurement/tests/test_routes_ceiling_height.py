"""Each room's and corridor's least ceiling height on the routes' parts (`space_least_ceiling_height`,
`corridor_least_ceiling_height`, inches), for the Building Code's 1003.2 ("The means of egress shall have a ceiling
height of not less than 7 feet 6 inches (2286 mm) above the finished floor", p.310), run through the real rules:
96 in passes, 84 in needs review (each exception only loosens the 90 in, never a fail), and a room with no ceiling
given is not measured, so needs review. Figures are worked by hand in the comments; none is taken from the code
under test."""

import copy
import sys
from pathlib import Path

import pytest

from model_measurement.routes import measure
from rule_format import parts as part_rules
from rule_format.rulebook import REPO, Context, load

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
SPACES, CORRIDORS = "general.bc_1003_2_ceiling_height", "general.bc_1003_2_ceiling_height_corridors"


def offices(**changed):
    """A corridor 0 to 30 by 0 to 6 ft (exit A at its west end), with three offices: r1 north-west (8 ft flat
    ceiling), r2 north-east (a 9 ft ceiling with a 7 ft soffit along its south 2 ft), r3 east (no ceiling given).
    Units are feet; the floor is at 0. `changed`: {room id: {key: value or None to drop it}}."""
    rooms = [room("c", rect(0, 0, 30, 6), name="Corridor"),
             room("r1", rect(0, 6.5, 14.75, 20), use="business", ceiling_height=8),
             room("r2", rect(15.25, 6.5, 30, 20), use="business"),
             room("r3", rect(30.5, 0, 40, 20), use="business")]
    del rooms[2]["ceiling_height"]
    rooms[2]["ceilings"] = [[[15.25, 6.5, 9], [30, 6.5, 9], [30, 20, 9], [15.25, 20, 9]],     # the whole room at 9 ft
                            [[15.25, 6.5, 7], [30, 6.5, 7], [30, 8.5, 7], [15.25, 8.5, 7]]]   # the soffit at 7 ft
    del rooms[3]["ceiling_height"]
    by_id = {r["id"]: r for r in rooms}
    for rid, keys in changed.items():
        for k, v in keys.items():
            if v is None:
                by_id[rid].pop(k, None)
            else:
                by_id[rid][k] = v
    doors = [door("a", (-0.25, 3), (0, 1), ("c", "outside"), exit_id="A"), door("d1", (7, 6.25), (1, 0), ("r1", "c")),
             door("d2", (22, 6.25), (1, 0), ("r2", "c")), door("d3", (30.25, 3), (0, 1), ("c", "r3"))]
    d = description(rooms, doors)
    d["story_outlines"] = [{"level": "L1", "outer": [list(p) for p in rect(-0.5, -0.5, 40.5, 20.5)],
                            "inner": [list(p) for p in rect(0, 0, 40, 20)]}]
    return d


@pytest.fixture(scope="module")
def got():
    return measure(offices())


@pytest.fixture(scope="module")
def ny():
    ctx = Context.for_jurisdiction(NY)
    return {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]}, ctx.allowed()


def _parts(got, kind):
    return {p["id"]: p for p in got["parts"][kind]}


def _rows(ny, rid, got):
    rules, allowed = ny
    return {r["id"]: r for r in part_rules.rows(rules[rid], got["parts"], {}, allowed)}


def test_a_flat_8_ft_ceiling_is_96_inches(got):
    assert _parts(got, "space")["r1"]["measures"]["space_least_ceiling_height"] == 96.0     # 8 ft x 12


def test_a_7_ft_soffit_under_a_9_ft_ceiling_gives_the_soffits_84_inches(got):
    # the least over the whole room: the soffit (7 ft x 12 = 84 in), never the 9 ft ceiling's 108
    assert _parts(got, "space")["r2"]["measures"]["space_least_ceiling_height"] == 84.0


def test_a_room_with_no_ceiling_given_is_not_measured_with_its_reason(got):
    r3 = _parts(got, "space")["r3"]
    assert "space_least_ceiling_height" not in r3["measures"]
    assert r3["not_measured"]["space_least_ceiling_height"] == (
        "the room's ceiling isn't given (a ceiling height, or the ceiling surfaces)")


def test_the_corridor_carries_its_own_height(got):
    assert _parts(got, "corridor")["c"]["measures"]["corridor_least_ceiling_height"] == 108.0   # the layout's 9 ft
    assert got["units"]["ceiling_height"] == "in"


@pytest.mark.parametrize("changed, why", [
    ({"ceiling_height": 8, "ceilings": [[[0, 0, 9], [30, 0, 9], [30, 6, 9], [0, 6, 9]]]}, "both a ceiling height"),
    ({"ceiling_height": None, "ceilings": [[[0, 0, 9], [15, 0, 9], [15, 6, 9], [0, 6, 9]]]}, "doesn't cover"),
    ({"ceiling_height": None, "ceilings": []}, "isn't a line"),
    ({"ceiling_height": "high"}, "ceiling height"),
])
def test_a_corridor_ceiling_that_cant_be_read_is_not_measured(changed, why):
    c = _parts(measure(offices(c=changed)), "corridor")["c"]
    assert "corridor_least_ceiling_height" not in c["measures"]
    assert why in c["not_measured"]["corridor_least_ceiling_height"]


def test_every_dead_end_part_of_a_corridor_carries_the_corridors_height():
    """Test 17's H-plan: two dead ends, two corridor parts, each with the corridor's own height (a part copied before
    the height was read would have none, so its row would need review on 'not measured yet')."""
    from test_routes_dead_ends import h_plan
    parts = _parts(measure(h_plan()), "corridor")
    assert set(parts) == {"c", "c (dead end 2)"}
    assert {k: p["measures"]["corridor_least_ceiling_height"] for k, p in parts.items()} == {
        "c": 108.0, "c (dead end 2)": 108.0}


def test_the_rules_pass_at_96_and_need_review_at_84_and_unmeasured(got, ny):
    rows = _rows(ny, SPACES, got)
    assert {k: r["outcome"] for k, r in rows.items()} == {"r1": "pass", "r2": "needs_review", "r3": "needs_review"}
    assert {k: r["outcome"] for k, r in _rows(ny, CORRIDORS, got).items()} == {"c": "pass"}
    # the reason shown for a low room (the checker adds it beside the row) names every exception, by its section
    for rid in (SPACES, CORRIDORS):
        [why] = [w["reason"] for w in ny[0][rid]["review_when"]]
        for section in ("1208.2", "1003.3", "1011.3", "1010.1.1", "1012.5.2", "406.2.2", "505.2", "never a fail"):
            assert section in why, (rid, section)


def test_no_height_ever_fails_and_90_inches_passes(ny):
    """Each of 1003.2's exceptions only loosens the 7 ft 6 in, and none is in the model: at any height under 90 in
    the row needs review, never a fail; at 90 in and over it passes."""
    rules, allowed = ny
    for rid, kind, m in ((SPACES, "space", "space_least_ceiling_height"),
                         (CORRIDORS, "corridor", "corridor_least_ceiling_height")):
        assert part_rules.never_fails(rules[rid])
        for h, want in ((0, "needs_review"), (60, "needs_review"), (89.99, "needs_review"), (90, "pass"),
                        (90.01, "pass"), (144, "pass")):
            [row] = part_rules.rows(rules[rid], {kind: [{"id": "p", "measures": {m: h}}]}, {}, allowed)
            assert row["outcome"] == want, (rid, h)


def test_a_room_marked_not_occupied_is_still_checked(ny):
    """202 MEANS OF EGRESS runs 'from any occupied portion', but a room no one occupies may still be one others'
    way out passes through, which isn't settled here: it is checked like any other room, so its 84 in still needs
    review (never left out as not applicable)."""
    got = measure(offices(r2={"not_occupied": True}))
    assert _rows(ny, SPACES, got)["r2"]["outcome"] == "needs_review"


def test_the_flat_ceiling_height_is_read_in_the_descriptions_units():
    d = offices()
    d["units"] = "in"
    for r in d["rooms"]:
        r["floor"] = [[x * 12, y * 12] for x, y in r["floor"]]
        if "ceiling_height" in r:
            r["ceiling_height"] = r["ceiling_height"] * 12
        if "ceilings" in r:
            r["ceilings"] = [[[x * 12, y * 12, z * 12] for x, y, z in piece] for piece in r["ceilings"]]
    for dr in d["doors"]:
        dr["plan"] = {**dr["plan"], "centre": [v * 12 for v in dr["plan"]["centre"]],
                      "clear_width": dr["plan"]["clear_width"] * 12, "wall_thickness": dr["plan"]["wall_thickness"] * 12}
    d["story_outlines"] = [{k: ([[x * 12, y * 12] for x, y in v] if k != "level" else v) for k, v in o.items()}
                           for o in copy.deepcopy(d["story_outlines"])]
    spaces = _parts(measure(d), "space")
    assert spaces["r1"]["measures"]["space_least_ceiling_height"] == 96.0
    assert spaces["r2"]["measures"]["space_least_ceiling_height"] == 84.0


def _low_room(**more):
    return room("x", rect(41, 0, 50, 20), use="business", ceiling_height=6, **more)


@pytest.mark.parametrize("change, named", [
    (lambda d: d["rooms"].append({k: v for k, v in _low_room().items() if k != "level"}), "x"),   # no level
    (lambda d: d["rooms"].append(_low_room(level="L3")), "x"),                                   # not a level listed
    (lambda d: d["doors"].append(door("dx", (40.25, 3), (0, 1), ("r3", "gone"))), "gone"),          # a room not given
])
def test_a_room_that_cant_be_placed_withholds_every_ceiling_height(ny, change, named):
    """Review round 3: a room with no level, on a level the model doesn't list, or one a door names that isn't given,
    is no part, so its 6 ft ceiling was no row and the rooms read passed. Every room's and corridor's height is
    withheld then, naming it: both rules need review, never a pass."""
    d = offices()
    change(d)
    got = measure(d)
    for kind, m in (("space", "space_least_ceiling_height"), ("corridor", "corridor_least_ceiling_height")):
        for p in got["parts"][kind]:
            assert m not in p["measures"], (p["id"], p["measures"].get(m))
            if p["id"] in ("r1", "r2", "c"):            # measured but for it (r3 keeps its own: no ceiling given)
                assert named in p["not_measured"][m] and "can't be read or placed" in p["not_measured"][m]
    assert _rows(ny, SPACES, got)["r1"]["outcome"] == "needs_review"
    assert {r["outcome"] for r in _rows(ny, CORRIDORS, got).values()} == {"needs_review"}


def test_a_door_to_the_outside_or_between_rooms_read_withholds_nothing(got):
    assert _parts(got, "space")["r1"]["measures"]["space_least_ceiling_height"] == 96.0
