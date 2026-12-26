"""The Building Code's occupant loads from each room's stated function (design_checker/occupant_load.py, section group 3
of docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md), worked by hand on the four-unit eval building
(test_data/test_sites/new_york/ithaca_city/four_unit_apartment/apartment.yaml): the inside of the exterior walls is
60 x 30 = 1,800 sq ft a story (202 FLOOR AREA, GROSS); each apartment 60 x 11.5 = 690 sq ft inside its walls, function
residential (Table 1004.5: 200 gross); the stairs are exits and the corridor a corridor, so they hold no load of their
own and their area is the apartments' support."""

import copy
import math
import random
import re
import sys

import pytest

from design_checker import code_scope, egress, occupant_load
from design_checker.egress import OCCUPANT_LOAD_FACTORS
from model_measurement.routes import ROOMS_ON_NO_STORY, OUTSIDE_UNREAD, ROOMS_BEYOND, ROOMS_OUTSIDE, ROOMS_OVERLAP, measure
from model_measurement import routes as routes_module
from model_measurement.routes import ROUTES_NOT_MEASURED as ROUTES_NOT_MEASURED_KEY
from rule_format import parts as part_rules
from rule_format.rulebook import REPO, Context, load

sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))       # the route tests' small layouts
import make_ny_build_data as build  # noqa: E402
from routes_layouts import description, door, rect, room  # noqa: E402

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
FACTORS = occupant_load.factors_of(NY / OCCUPANT_LOAD_FACTORS)
ALLOWED = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/ithaca_city").allowed()   # its uses
# a story's routes not measured, in the routes' words (an enclosed area with no Room, as on the Europa eval model)
ROUTES_OPEN = ("the story's routes aren't measured: the enclosed space An enclosed area on 1st floor has no Room (62.5 "
               "sq ft) has no room drawn in it: it may hold the most remote point or a route (open question 4)")


_MEASURED = {}


def _routes(desc):
    """The apartment's routes measured once (a room's function changes no geometry, and measuring takes a minute)."""
    if "routes" not in _MEASURED:
        _MEASURED["routes"] = measure(desc, ground={"flat": 0.0})   # the eval's stated ground: its doors out derived
    return copy.deepcopy(_MEASURED["routes"])


def _loads(desc, building=None):
    parts = _routes(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, building)
    return parts


def _values(part, name):
    if name in part["measures"]:
        return [part["measures"][name]]
    return [r["value"] for r in (part.get("readings") or {}).get(name) or []]


@pytest.fixture(scope="module")
def apartment():
    return build.interior_of()


def test_each_apartment_and_story_by_hand_with_the_increase_ruled_out(apartment):
    parts = _loads(apartment, {"occupant_load_increased": False})
    share = 1800 / 1380                                      # the story's gross over the gross rooms' areas
    for p in parts["space"]:
        if p["name"].startswith("Apartment"):
            assert _values(p, "space_occupant_load") == pytest.approx([690 / 200, 690 * share / 200])
        else:                                                # the stair enclosures: exits, no load of their own
            assert _values(p, "space_occupant_load") == []
    for s in parts["story"]:
        assert s["measures"]["story_gross_floor_area"] == pytest.approx(1800)
        # a story's load is the law's one count, its whole gross area at 200 (GOD-140; research note 2026-12-21
        # §1a), never the rooms' own areas alone (2 x 690 / 200), now that the increase is ruled out
        assert _values(s, "story_occupant_load") == pytest.approx([1800 / 200])
        assert "story_occupant_load" not in (s.get("readings") or {})


def test_the_upper_reading_is_one_per_7_sq_ft_while_1004_5_1_isnt_ruled_out(apartment):
    parts = _loads(apartment)
    apt = next(p for p in parts["space"] if p["name"].startswith("Apartment"))
    # its own area (Gordium's reading), its gross-up, and the increase under either (GOD-140, round 3 of #602): at
    # most the story's floor at 7 less the other apartment at its own area (averaging, open: review round 2 of #677)
    most = 1800 / 7 - 690 / 200
    assert _values(apt, "space_occupant_load") == pytest.approx([690 / 200, 690 * 1800 / 1380 / 200, most, most])
    # the story's two readings are the law's count and 1004.5.1's increase (named so), never the rooms alone
    assert _values(parts["story"][0], "story_occupant_load") == pytest.approx([1800 / 200, 1800 / 7])
    named = [r["named"] for r in parts["story"][0]["readings"]["story_occupant_load"]]
    assert named == [{occupant_load.INCREASE_QUESTION: occupant_load.AS_TABLE},
                     {occupant_load.INCREASE_QUESTION: occupant_load.INCREASED}]


def test_a_room_with_no_function_leaves_it_and_its_story_unmeasured(apartment):
    desc = copy.deepcopy(apartment)
    for r in desc["rooms"]:
        r.pop("function", None)
    parts = _loads(desc, {"occupant_load_increased": False})
    apt = next(p for p in parts["space"] if p["name"].startswith("Apartment"))
    assert _values(apt, "space_occupant_load") == []
    assert apt["not_measured"]["space_occupant_load"] == occupant_load.NOT_GIVEN
    assert "story_occupant_load" not in parts["story"][0]["measures"]
    assert "Apartment" in parts["story"][0]["not_measured"]["story_occupant_load"]


def test_a_net_function_is_one_value_and_a_function_sent_elsewhere_is_a_persons(apartment):
    desc = copy.deepcopy(apartment)
    for r in desc["rooms"]:
        if r.get("function"):
            r["function"] = "classroom"                       # 20 net
    parts = _loads(desc, {"occupant_load_increased": False})
    apt = next(p for p in parts["space"] if p["name"].startswith("Apartment"))
    assert apt["measures"]["space_occupant_load"] == pytest.approx(690 / 20)
    assert parts["story"][0]["measures"]["story_occupant_load"] == pytest.approx(2 * 690 / 20)
    for r in desc["rooms"]:
        if r.get("function"):
            r["function"] = "assembly_fixed_seats"            # 1004.6: the seats
    parts = _loads(desc, {"occupant_load_increased": False})
    apt = next(p for p in parts["space"] if p["name"].startswith("Apartment"))
    assert "1004.6" in apt["not_measured"]["space_occupant_load"]
    for r in desc["rooms"]:
        if r.get("function"):
            r["function"] = "apartment"                       # no such function
    apt = next(p for p in _loads(desc)["space"] if p["name"].startswith("Apartment"))
    assert "none of Table 1004.5's" in apt["not_measured"]["space_occupant_load"]


def test_every_factor_is_its_rows_number_on_the_second_reading():
    """Each frozen factor is a number the second reading of Table 1004.5 holds (text_verification.yaml), on the row
    the file quotes, and its quote ends in the factor and its 'gross' or 'net'."""
    from rule_format.rulebook import load
    data = load(NY / OCCUPANT_LOAD_FACTORS)
    second = load(NY / "text_verification.yaml")["pieces"]["Table 1004.5"]["second_reading_numbers"]
    for fid, e in data["functions"].items():
        q = e["source"]["quote"]
        if e["factor"] is None:
            assert e["elsewhere"] and e["area"] is None, fid
            continue
        # numbers.py reads "gross" as the number's unit, "net" not: a gross cell is "300 gross", a net one "30"
        assert (f"{e['factor']} gross" if e["area"] == "gross" else str(e["factor"])) in second, fid
        assert q.endswith(f"{e['factor']} {e['area']}"), (fid, q)
    assert data["increase_cap"]["sq_ft_per_occupant"] == 7
    assert "one occupant per 7 square feet" in data["increase_cap"]["source"]["quote"]


def test_a_walk_over_every_function_never_gives_less_than_the_table_or_the_increase_cap(apartment):
    """Section group 3's tightenings, walked: for every Table 1004.5 function with a factor, each room's occupant
    load is never less than its area / factor (1004.5: 'not less than'); a gross factor's upper reading is at least
    its grossed-up share; and unless 1004.5.1's increase is stated not taken (no, or not stated), the upper reading is
    at least one per 7 sq ft, for the room and for the story. A function the table sends elsewhere never gives one."""
    for fid, e in FACTORS["functions"].items():
        for increase in (False, True, None):
            desc = copy.deepcopy(apartment)
            for r in desc["rooms"]:
                if r.get("function"):
                    r["function"] = fid
            building = None if increase is None else {"occupant_load_increased": increase}
            parts = _loads(desc, building)
            for p in parts["space"]:
                if not p["name"].startswith("Apartment"):
                    continue
                got = _values(p, "space_occupant_load")
                if e["factor"] is None:
                    assert got == [], fid
                    continue
                assert min(got) == pytest.approx(690 / e["factor"]), fid
                if e["area"] == "gross":
                    assert max(got) >= 690 * 1800 / 1380 / e["factor"] - 1e-9, fid
                if increase is not False:
                    assert max(got) >= 690 / 7 - 1e-9, (fid, increase)
            story = _values(parts["story"][0], "story_occupant_load")
            if e["factor"] is not None:   # the law's count (GOD-140): the corridors, stairs and walls with a gross factor
                rest = (1800 - 1380) / e["factor"] if e["area"] == "gross" else 0
                assert min(story) == pytest.approx(2 * 690 / e["factor"] + rest), fid
                if increase is not False:
                    assert max(story) >= 1800 / 7 - 1e-9, (fid, increase)


# decision 1a's layouts (packages/model_measurement/tests/test_routes_served.py, test 20, worked there by hand): a
# corridor 0 to 40 by 0 to 6 with its exit; a room 10 to 20 by 6.5 to 16.5 (100 sq ft) off it; no story outline, so
# only net functions give a load here
CORRIDOR = room("c", rect(0, 0, 40, 6))
EXIT = door("x", (15, -0.25), (1, 0), ("c", "outside"), exit_id="A")


def _kitchen_closet(kitchen_fn, closet_fn):
    """A kitchen (100 sq ft) and a closet 10 to 14 by 17 to 20 (12 sq ft) whose only door opens into the kitchen:
    the closet is served through the kitchen (decision 1a)."""
    k = room("k", rect(10, 6.5, 20, 16.5), use="kitchen", lockable=False, function=kitchen_fn)
    cl = room("cl", rect(10, 17, 14, 20), use="closet", lockable=True,
              **({"function": closet_fn} if closet_fn else {}))
    return description([CORRIDOR, k, cl], [EXIT, door("kc", (15, 6.25), (1, 0), ("k", "c")),
                                            door("clk", (12, 16.75), (1, 0), ("cl", "k"))])


def _space(parts, pid):
    return next(p for p in parts["space"] if p["id"] == pid)


def test_a_room_a_loaded_closet_is_served_through_carries_it_so_its_own_load_isnt_given():
    """1004.2: the occupant load of a room others egress through adds theirs. A closet with no function holds none,
    so the kitchen's is its own, 100 / 20 = 5 (classroom, net); a closet stating one (exhibit gallery, 30 net: 12 /
    30 = 0.4) egresses through the kitchen, so the kitchen's 5 alone would understate it: not given, and why said.
    Review of group 3 (2026-11-24)."""
    desc = _kitchen_closet("classroom", None)
    parts = measure(desc)["parts"]
    assert _space(parts, "cl")["more"]["served_through"] == "k"
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(5)
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    k = _space(parts, "k")
    assert "space_occupant_load" not in k["measures"] and not (k.get("readings") or {}).get("space_occupant_load")
    said = k["not_measured"]["space_occupant_load"]       # GOD-130: summed as a door's, waiting on the mezzanine fact
    assert "cl egresses through it (1004.2" in said or said.startswith("other rooms' egress passes through it (1004.2")
    assert _space(parts, "cl")["measures"]["space_occupant_load"] == pytest.approx(12 / 30)
    desc = _kitchen_closet("classroom", "apartment")                  # the closet's own load not worked out
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    assert "space_occupant_load" not in _space(parts, "k")["measures"]


def test_a_room_an_unread_closet_egresses_through_keeps_its_own_load_only():
    """Review round 1 of #498 (GOD-14): the closet not read (what stands on its floor not given), the story's routes
    are measured round it (routes: the solid reading), but the closet has no routes, so nobody can say it egresses
    through the kitchen. The kitchen's 5 alone would understate its 1004.2 load (5.4 with the closet's): its load is
    its own only, as on a story not measured, never the space's."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    [cl] = [r for r in desc["rooms"] if r["id"] == "cl"]
    del cl["obstructions"]
    parts = measure(desc)["parts"]
    k = _space(parts, "k")
    assert "space_common_path" in k["measures"]                       # measured round the closet (the solid reading)
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    assert "space_occupant_load" not in k["measures"] and not (k.get("readings") or {}).get("space_occupant_load")
    assert k["more"]["routes_not_measured"].startswith("the story's routes are measured round cl")


def test_a_load_served_through_a_chain_reaches_every_room_on_it():
    """Decision 1a's chain (test_routes_served.py's storeroom chain, 13 drawn here as a closet: a closet off closet 13
    off storeroom 14 off the corridor): a closet stating a function (12 sq ft, exhibit gallery, 30 net) egresses
    through 13 and 14, so 14's own load (100 sq ft, vocational shop, 50 net: 2) isn't its cumulative one, though 13
    between them holds none."""
    def chain(closet_fn):
        return description([CORRIDOR, room("s14", rect(10, 6.5, 20, 16.5), use="accessory_storage", lockable=False,
                                           function="vocational_shop"),
                            room("s13", rect(10, 17, 20, 27), use="closet", lockable=False),
                            room("cl", rect(13, 27.5, 17, 30.5), use="closet", lockable=True,
                                 **({"function": closet_fn} if closet_fn else {}))],
                           [EXIT, door("s14c", (15, 6.25), (1, 0), ("s14", "c")),
                            door("s13", (15, 16.75), (1, 0), ("s13", "s14")),
                            door("cls13", (15, 27.25), (1, 0), ("cl", "s13"))])
    desc = chain(None)
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    assert _space(parts, "s14")["measures"]["space_occupant_load"] == pytest.approx(2)
    desc = chain("exhibit_gallery_museum")
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    s14 = _space(parts, "s14")
    said = s14["not_measured"]["space_occupant_load"]
    assert "space_occupant_load" not in s14["measures"] and ("cl egresses through it" in said or said.startswith(
        "other rooms' egress passes through it (1004.2"))
    assert _space(parts, "cl")["measures"]["space_occupant_load"] == pytest.approx(12 / 30)


def test_a_function_on_a_room_marked_a_corridor_or_an_exit_is_said_never_dropped(apartment):
    """A room marked a corridor is never a space, and a space that is itself an exit holds no load, so a function
    stated on either would give none: its story's load is left not worked out, saying why; the other story's still is
    (an exit's: review of group 3, round 1, 2026-11-24)."""
    for rid, words in (("L1C", "'s use is corridor, yet it states the function 'mercantile'"),
                       ("L1SW", "is itself an exit (a door into it is an exit enclosure's or passageway's), yet "
                                "states the function 'mercantile'")):
        desc = copy.deepcopy(apartment)
        next(r for r in desc["rooms"] if r["id"] == rid)["function"] = "mercantile"
        parts = _loads(desc, {"occupant_load_increased": False})
        l1, l2 = parts["story"]
        assert "story_occupant_load" not in l1["measures"] and not (l1.get("readings") or {}).get(
            "story_occupant_load"), rid
        assert words in l1["not_measured"]["story_occupant_load"], rid
        assert _values(l2, "story_occupant_load") == pytest.approx([1800 / 200])   # the law's one count (GOD-140)


def test_a_room_holding_no_load_says_why_in_words_that_are_true():
    """Review of group 3, round 1 (P3, 2026-11-24): an exit, a closet with no function, and a story of no loaded
    room each say why they hold none (never the routes' old 'no mark for it in the model yet': the Function mark
    exists); a story whose rooms outgrow its gross floor area says that, not that the area isn't measured."""
    parts = {"story": [{"id": "L1", "measures": {"story_gross_floor_area": 100}, "not_measured": {}}],
             "space": [{"id": "x", "within": "L1", "measures": {"space_is_exit": True, "space_floor_area": 50},
                        "not_measured": {"space_occupant_load": "Gordium has no mark for it in the model yet"}},
                       {"id": "cl", "within": "L1", "measures": {"space_is_exit": False, "space_floor_area": 20},
                        "not_measured": {"space_occupant_load": "Gordium has no mark for it in the model yet"}}]}
    desc = {"rooms": [{"id": "x", "use": "other"}, {"id": "cl", "use": "closet"}]}
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    x, cl = parts["space"]
    assert x["not_measured"]["space_occupant_load"] == occupant_load.IS_EXIT
    assert "a closet with no function stated holds no occupant load" in cl["not_measured"]["space_occupant_load"]
    assert parts["story"][0]["not_measured"]["story_occupant_load"] == occupant_load.STORY_NONE
    over = {"story": [{"id": "L1", "measures": {"story_gross_floor_area": 100}, "not_measured": {}}],
            "space": [{"id": "b", "within": "L1", "measures": {"space_is_exit": False, "space_floor_area": 300},
                       "not_measured": {}}]}
    occupant_load.apply(over, {"rooms": [{"id": "b", "use": "other", "function": "business"}]}, FACTORS,
                        {"occupant_load_increased": False})
    assert over["space"][0]["not_measured"]["space_occupant_load"] == occupant_load.AREAS_OVER
    over["story"][0]["measures"].pop("story_gross_floor_area")
    over["space"][0]["not_measured"].clear()
    occupant_load.apply(over, {"rooms": [{"id": "b", "use": "other", "function": "business"}]}, FACTORS,
                        {"occupant_load_increased": False})
    assert over["space"][0]["not_measured"]["space_occupant_load"] == occupant_load.GROSS_NOT_MEASURED


# The walk over group 3's facts through the whole Building Code check: each apartment's function (net, gross, sent
# elsewhere, none, not the table's), whether others pass through it, a function on a stair (an exit: none) or on the
# corridor, the building's group, sprinkler system and 1004.5.1 increase. The routes are the apartment's as measured
# (a function changes no geometry; `pass_through` is read here only by occupant_load.py, so the routes' own figures
# stay the drawn building's).
WALK_FUNCTIONS = (None, "residential", "business", "dormitory", "classroom", "assembly_concentrated", "mercantile",
                  "exercise_room", "storage_stock_shipping", "assembly_fixed_seats", "concentrated_business",
                  "no_such_function")
WALK_GROUPS = (["R-2"], ["B"], ["A-2"], ["M"], ["E"], ["S-1"], ["F-1"], ["R-1"], ["I-1"], ["I-2"], ["R-2", "B"])
WALK_CASES = 40
LOADS = ("space_occupant_load", "story_occupant_load", "corridor_occupant_load")
APARTMENTS = ("S", "N")                                     # each 60 x 11.5 = 690 sq ft inside its walls
EPS = 1e-9


def _load_rules():
    """The Building Code rules that read an occupant load (their check, review_when or applies_when names one)."""
    rules = load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]
    return {r["id"] for r in rules if re.search(r"(space|story|corridor)_occupant_load", str(
        [r.get(k) for k in ("check", "review_when", "applies_when")]))}


def _collapse(parts, how):
    """One reading of the occupant loads: `low` / `high` puts each two-reading load at that end; `zero` / `huge`
    gives each load not worked out 0 or a million, or where it has a proven ceiling (occupant_load._bounds) that
    ceiling, the most it can be (a pass on a load not worked out must hold whatever it can be)."""
    for kind, name in (("space", LOADS[0]), ("story", LOADS[1]), ("corridor", LOADS[2])):
        for p in parts.get(kind) or []:
            rs = (p.get("readings") or {}).get(name)
            if how in ("low", "high") and rs:
                p["measures"][name] = (min if how == "low" else max)(r["value"] for r in rs)
                del p["readings"][name]
                p["not_measured"].pop(name, None)
            elif how in ("zero", "huge") and not rs and name not in p["measures"]:
                top = ((p.get("bounds") or {}).get(name) or {}).get(occupant_load.BOUND)
                p["measures"][name] = 0 if how == "zero" else 1e6 if top is None else top
                p["not_measured"].pop(name, None)
    return parts


def _rows(got, rules):
    out = {}
    for r in got["rows"]:
        if r["rule"] in rules:
            out.setdefault((r["rule"], r["id"]), []).append(r["outcome"])
    return out


def _walk_case(rng, apartment):
    desc = copy.deepcopy(apartment)
    for r in desc["rooms"]:
        kind = r["id"][2:]
        if kind in APARTMENTS:
            r["function"] = rng.choice(WALK_FUNCTIONS)
            r["pass_through"] = rng.random() < 0.2
        elif kind in ("SW", "SE") and rng.random() < 0.15:
            r["function"] = rng.choice(WALK_FUNCTIONS[1:])      # an exit enclosure holds none: a function on it is said
        elif kind == "C" and rng.random() < 0.1:
            r["function"] = "mercantile"
        if r.get("function") is None:
            r.pop("function", None)
    increase = rng.choice((None, True, False))
    others = rng.choice((None, True, False, False))        # section group 4: other levels reach a corridor
    amb = rng.choice((None, True, False))                   # Table 1020.3: an ambulatory care facility
    desc["building"] = {"occupancy_groups": rng.choice(WALK_GROUPS), "existing_building_work": False,  # a new building
                        "sprinkler_system": rng.choice(("none", "nfpa_13")),
                        **({} if increase is None else {"occupant_load_increased": increase}),
                        **({} if others is None else {occupant_load.OTHER_LEVELS: others}),
                        **({} if amb is None else {"ambulatory_care_facility": amb})}
    for fact in occupant_load.NO_FACTS:                                          # the ceiling's facts
        got = rng.choice((None, True, False, False))
        if got is not None:
            desc["building"][fact] = got
    return desc, increase


def _check_the_laws_loads(desc, increase, parts):
    """1004.5 (never less than area / factor; gross apportioned over the story's support), 1004.5.1 (at least one per
    7 sq ft while the increase isn't stated not taken), 1004.2 (a room passed through: not given), and a story's
    load given only where every room's is worked out, its lower end their sum."""
    rooms = {r["id"]: r for r in desc["rooms"]}
    for story in parts["story"]:
        level = story["id"]
        apts = [rooms[level + a] for a in APARTMENTS]
        entries = [FACTORS["functions"].get(r.get("function")) if isinstance(r.get("function"), str) else None
                   for r in apts]
        worked = [e is not None and e["factor"] is not None for e in entries]
        net = sum(690 for e, w in zip(entries, worked) if w and e["area"] == "net")
        gross = sum(690 for e, w in zip(entries, worked) if w and e["area"] == "gross")
        for r, e, w in zip(apts, entries, worked):
            p = next(q for q in parts["space"] if q["id"] == r["id"])
            got = _values(p, LOADS[0])
            # (GOD-130: a room marked Pass through is summed as a door is: where nobody else on its story passes and
            # the building rules out a mezzanine and occupied outdoor areas, its own load; else not given, saying why)
            if not w or (r["pass_through"] and got == []):
                assert got == [] and p["not_measured"][LOADS[0]], (r["id"], r.get("function"))
                continue
            assert min(got) == pytest.approx(690 / e["factor"]), r["id"]
            if e["area"] == "gross":
                assert max(got) >= 690 * (1800 - net) / gross / e["factor"] - EPS, r["id"]
            if increase is not False:
                assert max(got) >= 690 / 7 - EPS, r["id"]
        for stair in ("SW", "SE"):
            assert _values(next(q for q in parts["space"] if q["id"] == level + stair), LOADS[0]) == []
        got = _values(story, LOADS[1])
        # section group 4: the corridor's load is none and the whole story's (its upper end), only where the
        # building says no other level's occupants reach it (1004.2.2, 1004.2.3, 1005.6); else not worked out
        corridor = next(c for c in parts["corridor"] if c["id"] == level + "C")
        if desc["building"].get(occupant_load.OTHER_LEVELS) is False and got:
            assert _values(corridor, LOADS[2]) == pytest.approx([0, max(got)]), level
        else:
            assert _values(corridor, LOADS[2]) == [] and corridor["not_measured"][LOADS[2]], level
        if not all(worked) or any(rooms[level + k].get("function") for k in ("C", "SW", "SE")):
            assert got == [] and story["not_measured"][LOADS[1]], level
            continue
        # the law's count (GOD-140): every room's own area / its factor, and the area outside the rooms at the
        # densest gross factor where any room's factor is gross (never fewer: research note §1a, §1c)
        own = sum(690 / e["factor"] for e in entries)
        gross_fs = [e["factor"] for e in entries if e["area"] == "gross"]
        assert min(got) == pytest.approx(own + ((1800 - net - gross) / min(gross_fs) if gross_fs else 0)), level
        if increase is not False:
            assert max(got) >= 1800 / 7 - EPS, level


def test_a_walk_over_group_3s_facts_never_passes_where_a_reading_or_a_load_not_worked_out_could_fail(
        apartment, monkeypatch):
    """Every row of every rule reading an occupant load: a pass holds at both ends of the load's readings (and,
    where the load isn't worked out, at no load and at a million), a fail fails at both; the loads themselves are the
    law's (above). 40 seeded cases (the seed fixed, so a failure names its case)."""
    routes = _routes(apartment)
    monkeypatch.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
    applied = occupant_load.apply
    rules, rng, seen = _load_rules(), random.Random(1004), set()
    # only the rules the walk asserts on, checked: the same rows as the whole laws' (the rules read the measured parts,
    # never each other's rows), a sixth of the time, so the walk's 200 checks stay well inside the 15 minutes a test
    # may take (main's Windows run, 2026-12-17: the worker was stopped mid-walk, after the Chapter 5 tables merged)
    whole = egress.laws("regulations/jurisdictions/new_york/ithaca_city")
    laws = {**whole, "laws": [{**law, "rules": [r for r in law["rules"] if r["id"] in rules]} for law in whole["laws"]]}
    values = {"use": "multiple_family", "dwelling_units": 4}

    def run(desc, how=None):
        monkeypatch.setattr(occupant_load, "apply",
                            applied if how is None else lambda *a: _collapse(applied(*a), how))
        # an apartment's use beside a Group R, an office's beside groups people don't sleep in (GOD-64: a dwelling use
        # with no Group R stated needs review for which code governs, so the walk's other groups get a use of theirs)
        groups = desc["building"]["occupancy_groups"]
        said = values if any(g.startswith("R-") for g in groups) else {"use": "business_or_professional_office"}
        return egress.check(laws, desc, said, ALLOWED, ground={"flat": 0.0})

    assert len(rules) >= 20
    for case in range(WALK_CASES):
        desc, increase = _walk_case(rng, apartment)
        base = run(desc)
        _check_the_laws_loads(desc, increase, base["interior"]["parts"])
        rows = _rows(base, rules)
        variants = {how: _rows(run(desc, how), rules) for how in ("low", "high", "zero", "huge")}
        for key, outcomes in rows.items():
            seen.update(outcomes)
            for how, other in variants.items():
                if "pass" in outcomes:
                    assert set(other[key]) <= {"pass", "not_applicable"}, (case, key, how, other[key], desc["building"])
                if "fail" in outcomes and how in ("low", "high"):
                    assert set(other[key]) == {"fail"}, (case, key, how, other[key], desc["building"])
    assert {"pass", "fail", "needs_review"} <= seen          # the walk reaches every verdict


def test_a_storeroom_with_no_function_is_never_a_room_of_no_one():
    """Review of group 3, round 1 (2026-11-24): Table 1004.5 gives accessory storage its own factor (300 gross), and
    202 NET FLOOR AREA leaves out only closets and toilet rooms, so a storeroom with no function stated is a room
    like any other: its load, and its story's, aren't worked out. Before, it held none, and a story of net rooms only
    (a 100 sq ft classroom, 20 net, with a 12 sq ft storeroom off it) gave the classroom's 5 as the story's."""
    k = room("k", rect(10, 6.5, 20, 16.5), use="kitchen", lockable=False, function="classroom")
    st = room("st", rect(10, 17, 14, 20), use="accessory_storage", lockable=True)
    desc = description([CORRIDOR, k, st], [EXIT, door("kc", (15, 6.25), (1, 0), ("k", "c")),
                                           door("stk", (12, 16.75), (1, 0), ("st", "k"))])
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    story = parts["story"][0]
    assert "story_occupant_load" not in story["measures"] and not (story.get("readings") or {}).get(
        "story_occupant_load")
    assert "st" in story["not_measured"]["story_occupant_load"]
    assert _space(parts, "st")["not_measured"]["space_occupant_load"] == occupant_load.NOT_GIVEN
    st["function"] = "accessory_storage_mechanical"                    # stated: 12 / 300 = 0.04, served through k
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    assert "space_occupant_load" not in _space(parts, "k")["measures"]


def test_an_exits_reason_never_says_no_rule_asks_for_its_load(apartment, monkeypatch):
    """Review of group 3, round 2 (P3, 2026-11-24): an exit's reason once said 'the rules for the rooms exits serve
    ask nothing of it', which no rule's own words guarantee: it says only that an exit holds no load, so a rule
    reading one is a person's check. Group I-4's 1006.2.1 now lets an exit be (group 1's space_is_exit guard): on the
    apartment taken as I-4, with no sprinkler system, each stair enclosure's row passes, never a fail."""
    assert "ask nothing" not in occupant_load.IS_EXIT and "person's check" in occupant_load.IS_EXIT
    routes = _routes(apartment)
    monkeypatch.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
    desc = copy.deepcopy(apartment)
    desc["building"] = {"occupancy_groups": ["I-4"], "sprinkler_system": "none", "existing_building_work": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc,
                       {"use": "multiple_family", "dwelling_units": 4}, ALLOWED)
    rows = [r for r in got["rows"] if r["rule"] == "general.bc_1006_2_1_two_exits"
            and r["id"] in {"L1SW", "L1SE", "L2SW", "L2SE"}]
    assert len(rows) == 4 and {r["outcome"] for r in rows} == {"pass"}, rows

def test_the_panel_never_asks_for_a_mark_revit_does_not_have():
    """Group 3 review rounds 4 and 14: the panel never asks to mark an occupant load (no host has that mark). On
    Ben's trial request (the four-unit apartment as Revit sends it), a room with no function is asked for its function,
    the room mark Gordium: Function (PR #191: 'Set the room's function', field rooms[].function), selecting the rooms
    only (never a story's level: round 14); a closet or toilet with none is never asked to set it (the mark's tooltip
    says to leave it blank there: round 14); and every 'Gordium: ...' mark the answer or these words name is one the
    add-in defines (apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs)."""
    import json
    from design_checker.__main__ import answer
    request = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json"
    sent = json.loads(request.read_text(encoding="utf-8"))
    text = json.dumps(answer(sent), ensure_ascii=False)
    assert "Mark the occupant load in the model" not in text
    assert "Fix the model so the occupant load can be measured" not in text
    assert "Set the room's function" in text and '"rooms[].function"' in text   # its own mark (PR #191)
    rooms = {r["id"] for r in sent["interior"]["rooms"]}
    asks = [a for i in json.loads(text)["result"]["view"]["items"] for a in i.get("asks") or []
            if a.get("field") == occupant_load.FUNCTION_FIELD]
    assert asks and all(set(a.get("elements") or []) <= rooms for a in asks), asks      # round 14: never a level
    for use in ("closet", "toilet"):                     # round 5: a closet or toilet Revit marks, with no function
        marked = copy.deepcopy(sent)
        marked["interior"]["rooms"][0]["use"] = use
        got = json.dumps(answer(marked), ensure_ascii=False)
        assert f"a {use} with no function stated" in got, use
        assert "Fix the model so the occupant load can be measured" not in got, use
        assert "Mark the occupant load in the model" not in got, use
        closet = marked["interior"]["rooms"][0]["id"]
        assert not any(closet in (a.get("elements") or []) for i in json.loads(got)["result"]["view"]["items"]
                       for a in i.get("asks") or [] if a.get("field") == occupant_load.FUNCTION_FIELD), use   # round 14
    text += got
    cs = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
    marks = set(re.findall(r'"(Gordium: [^"]+)"', cs))
    # the "has none" ticks, named "Gordium: This house has no " + their name (Marks.cs NoneTick: GOD-19's ramp tick)
    marks |= {"Gordium: This house has no " + n for n in re.findall(r'NoneTick\(\s*"([^"]+)"', cs)}
    words = " ".join([text, *(v for v in vars(occupant_load).values() if isinstance(v, str)),
                      load(NY / "state.yaml")["waiting_why"]])
    # ("Not checked yet by Gordium: General building height ..." names a section, never a mark: Chapters 5 and 6, B1)
    named = set(re.findall(r"(?<!by )Gordium: [A-Z][A-Za-z ]*[a-z]", words))
    assert {"Gordium: Use", "Gordium: Exit"} <= named        # the waiting sentence names the marks it means
    assert all(any(n == m or n.startswith(m + " ") for m in marks) for n in named), named


def test_a_story_names_a_missing_function_only_where_a_room_lacks_one():
    """Group 3 review round 5 (P3, 2026-11-24): a story whose rooms are open for another reason (a floor area not
    measured, a function the table sends elsewhere) never says a function is what's missing; one with a room of no
    function does, asking for that function (the room mark Gordium: Function, round 14)."""
    stated = occupant_load.FUNCTION_STATED
    def story_words(rooms, measures):
        parts = {"story": [{"id": "L1", "measures": {"story_gross_floor_area": 1000}, "not_measured": {}}],
                 "space": [{"id": r["id"], "within": "L1", "measures": dict(m, space_is_exit=False), "not_measured": {}}
                           for r, m in zip(rooms, measures)]}
        occupant_load.apply(parts, {"rooms": rooms}, FACTORS, {"occupant_load_increased": False})
        return parts["story"][0]["not_measured"]["story_occupant_load"]
    other = story_words([{"id": "a", "use": "other", "function": "business"},
                         {"id": "b", "use": "other", "function": "assembly_fixed_seats"}],
                        [{}, {"space_floor_area": 100}])
    assert "a, b" in other and stated not in other
    missing = story_words([{"id": "a", "use": "other", "function": "business"}, {"id": "c", "use": "other"}],
                          [{"space_floor_area": 100}, {"space_floor_area": 100}])
    assert "(c)" in missing and missing.endswith(stated)
    elsewhere = story_words([{"id": "m", "use": "other", "function": "mall"}], [{"space_floor_area": 100}])
    assert "(m)" in elsewhere and elsewhere.endswith(occupant_load.STORY_STATED)      # round 7: by hand, as its room


def _asked(why):
    """The panel's ask for a one-door space whose occupant load isn't worked out for `why` (panel_data.causes, then
    ui_data's headline), on 1006.2.1.1, a rule that reads it."""
    from design_checker import panel_data, ui_data
    from design_checker.each_part import GORDIUM_GAPS
    rule = next(r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]
                if r["id"] == "general.bc_1006_2_1_1_three_or_more_exits")
    part = {"id": "p", "measures": {"space_is_exit": False, "space_exit_count": 2},
            "not_measured": {"space_occupant_load": why}}
    row = {"outcome": "needs_review", "id": "p", "values": dict(part["measures"])}
    found = panel_data.causes(rule, row, None, part, None, part["not_measured"],
                              {}, ALLOWED, GORDIUM_GAPS)
    return [ui_data._from_cause(c, "space")["headline"] for c in found]


def _asked_corridor(why):
    """The panel's ask for a corridor whose occupant load isn't worked out for `why`, on Table 1020.3's rule."""
    from design_checker import panel_data, ui_data
    from design_checker.each_part import GORDIUM_GAPS
    rule = next(r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]
                if r["id"] == "general.bc_table_1020_3_corridor_width")
    # the building facts the rule reads stated (group 4b's dwelling-unit fact too, and Chapter 4 part a's: no mall,
    # whose 402.8 band reads special_egress_spaces), so only the load is asked
    part = {"id": "c", "measures": {"corridor_width": 40}, "not_measured": {"corridor_occupant_load": why}}
    stated = {"occupancy_group": "R-2", "ambulatory_care_facility": False, "corridors_within_dwelling_units": True,
              "special_egress_spaces": False}
    row = {"outcome": "needs_review", "id": "c", "values": {**part["measures"], **stated}}
    law = Context.for_jurisdiction(NY).allowed()           # the Building Code's own facts, each with its kind
    found = panel_data.causes(rule, row, None, part, None, part["not_measured"], stated, law, GORDIUM_GAPS)
    return [ui_data._from_cause(c, "corridor")["headline"] for c in found]


def test_every_reason_for_a_load_not_worked_out_is_asked_the_way_it_can_be_answered():
    """Group 3 review rounds 6 and 7 (2026-11-25): a load Gordium or a person must work out (no function, a room
    others pass through or a loaded room is served through, a function the table sends elsewhere, an exit, a closet or
    toilet with no function, a story of no loaded room, or one left open by a room sent elsewhere) is asked for by
    hand; a room with no function, and a story left open by one, is asked for that function, the room mark Gordium:
    Function (PR #191, round 14); only what the model itself can fix (an outline, a floor area, a function value no
    table row has, a use or exit against a function) is a model fix; none is ever an occupant load to mark. The class: every reason occupant_load.py defines, so a
    new one can't slip through unclassified; and none says a function 'is stated' when it isn't."""
    ol = occupant_load
    by_hand, model, function = "by hand", "model", "function"
    reasons = {
        "NOT_GIVEN": (ol.NOT_GIVEN, function), "NO_LOAD": (ol.NO_LOAD.format(use="closet"), by_hand),
        "THROUGH": (ol.THROUGH, by_hand), "SERVED": (ol.SERVED.format(names="st", es="es", their="its"), by_hand),
        "ELSEWHERE": (ol.ELSEWHERE.format(f="mall", where="402.8.2"), by_hand), "IS_EXIT": (ol.IS_EXIT, by_hand),
        "STORY_NONE": (ol.STORY_NONE, by_hand), "STORY_EMPTY": (ol.STORY_EMPTY, by_hand), "VESTIBULE_LOAD": (ol.VESTIBULE_LOAD, by_hand),
        "VESTIBULE_CLASH": (ol.VESTIBULE_CLASH.format(name="v", why="its use is kitchen"), model),
        "STORY_OPEN": (ol.STORY_OPEN.format(names="k"), model),                   # its rooms' floor areas, say
        "UNKNOWN": (ol.UNKNOWN.format(f="apartment"), model),
        "EXIT_FUNCTION": (ol.EXIT_FUNCTION.format(name="s", f="business"), model),
        "CORRIDOR_FUNCTION": (ol.CORRIDOR_FUNCTION.format(name="c", f="business"), model),
        "GROSS_NOT_MEASURED": (ol.GROSS_NOT_MEASURED, model), "AREAS_OVER": (ol.AREAS_OVER, model),
        "NO_FLOOR_AT_SEVEN": (ol.NO_FLOOR_AT_SEVEN, model),        # GOD-197: the story's outline is the model's to draw
        "NO_FLOOR_AT_SEVEN_TAKEN": (ol.NO_FLOOR_AT_SEVEN_TAKEN, model),
        # GOD-201: a door whose most at 7 takes the floor outside its rooms, not known (the outline is the model's)
        "DOOR_FLOOR_UNKNOWN": (ol.DOOR_FLOOR_UNKNOWN.format(why="its outline isn't drawn"), model),
        "DOOR_FLOOR_UNKNOWN_TAKEN": (ol.DOOR_FLOOR_UNKNOWN_TAKEN.format(why="its outline isn't drawn"), model),
        # GOD-172: a room outside the story's inner outline (the outline or the room is the model's to put right)
        "ROOMS_OUTSIDE_WORDS": (ol._outside_words(["k"]), model),
        "ROOMS_OUTSIDE_NET_WORDS": (ol._outside_words(["k"], net_only=True), model),
        # GOD-194: rooms that overlap one another (the model's to draw apart)
        "ROOMS_OVERLAP_WORDS": (ol._overlap_words({"k": 2.0, "j": 2.0}, {"k": "k", "j": "j"}), model),
        "UNREAD_ROOMS": (ol.UNREAD_ROOMS, model),                   # a room of the description that can't be read
        "DOOR_ROOMS_OPEN": (ol.DOOR_ROOMS_OPEN.format(names="k"), model),     # a door's, as a story's (its rooms')
        "DOOR_MEZZANINE": (ol.DOOR_MEZZANINE, by_hand), "DOOR_OUTDOOR": (ol.DOOR_OUTDOOR.format(names="k"), by_hand),
        # GOD-19: another story whose load isn't worked out (its rooms: the model's, as a story's own reason)
        "DOOR_OTHER_OPEN": (ol.DOOR_OTHER_OPEN.format(levels="Level 3"), model),
        "EXIT_STAIR_ROOM": (ol.EXIT_STAIR_ROOM.format(above="Stair (S-2)"), by_hand),
        "DOOR_OTHER_OUTDOOR": (ol.DOOR_OTHER_OUTDOOR, by_hand),
        # section group 4: a corridor's (asked on the corridor, below: _asked_corridor)
        "CORRIDOR_NOT_RULED_OUT": (ol.CORRIDOR_NOT_RULED_OUT, "mark"),    # Gordium: Other levels reach corridors
        "CORRIDOR_OTHER_LEVELS": (ol.CORRIDOR_OTHER_LEVELS, by_hand),
        # the statement the model's routes contradict (the 2026-12-21 correctness audit): worked out by hand
        "CORRIDOR_STATED_CONTRADICTED": (ol.CORRIDOR_STATED_CONTRADICTED.format(rooms="STAIR 2 (S2-1)"), by_hand),
        "CORRIDOR_STAIR_IN_IT": (ol.CORRIDOR_STAIR_IN_IT, by_hand),
        "CORRIDOR_NO_STORY": (ol.CORRIDOR_NO_STORY, by_hand),
        # the egress UI audit's finding 5: a story waiting on its rooms' functions asks those, never by hand
        "CORRIDOR_NO_FUNCTION": (ol.CORRIDOR_NO_FUNCTION, function),
        # the floor area measured whatever the routes (2026-12-02): the routes, an exit, a room drawn are the model's
        "AREA_OPEN": (ol.AREA_OPEN, model),
        "OWN_ONLY": (ol.OWN_ONLY.format(own="44.3", area=665.0, factor=15, basis="net", why=ROUTES_OPEN), model),
        "EXIT_UNKNOWN": (ol.EXIT_UNKNOWN.format(why=ROUTES_OPEN), model),
        # GOD-130: a room others pass through whose sum isn't worked out (a door's reason, in the room's words)
        "PASSED_OPEN": (ol.PASSED_OPEN.format(why=ol.DOOR_ROOMS_OPEN.format(names="k")) + ": " + ol.LOAD_STATED,
                        by_hand),
    }
    fragments = {"QUESTION", "LOWER", "UPPER", "FUNCTION_STATED", "FUNCTION_FIELD", "FUNCTION_ROOMS", "LOAD_STATED",
                 "STORY_STATED", "STORY_FUNCTION", "OTHER_LEVELS", "OTHER_LEVELS_FIELD", "CORRIDOR_QUESTION", "CORRIDOR_NONE", "CORRIDOR_STORY", "CORRIDOR_BY_HAND",
                 "CORRIDOR_READINGS", "FUNCTIONS_ONLY",     # the readings' own words: a load given, never asked
                 "DOOR_QUESTION", "DOOR_MUST", "DOOR_MAY", "DOOR_READINGS",     # a door's two readings' (the same)
                 "DOOR_READINGS_OTHER", "DOOR_READINGS_OTHER_WAYS", "EXIT_STAIR_BELOW",   # GOD-19: words; a `more` key
                 "DOOR_QUESTION_OTHER", "DOOR_OWN_LEAST", "DOOR_WITH_OTHERS",   # its readings' names  # and with other stories' (GOD-19); a `more` key
                 # the ceiling's (a load bounded, never a reason a load isn't given; BOUND_FACT_WHY is a fact's ask)
                 "NOT_BY_AREA", "OUTDOOR", "MEZZANINES", "BOUND", "IF_STATED",
                 "BOUND_WHY", "BOUND_FACT_WHY", "DOOR_OTHER_ROOF",   # (a fragment of DOOR_OTHER_OPEN's, GOD-135)
                 "DOOR_OTHER_OUTSIDE",                  # (another of DOOR_OTHER_OPEN's, GOD-172)
                 "UNLISTED_LEVEL", "WAY_IN_UNPROVEN", "WAY_IN_BELOW", "WAY_IN_GROUND_REFUSED",   # the routes' own notes, imported (GOD-135)
                 "STORIES_SHORT", "STORIES_PENTHOUSE", "STORIES_FLOOR_UNREAD",    # and GOD-183's (#644)
                 "SEATING_STORY", "SEATING_SPACE",       # the assembly seating measures' names (1030.7), never a reason
                 # the building's greatest story load (a building measure's name and words, never a part's reason)
                 "GREATEST", "GREATEST_WORDS",
                 "OWN_LOAD", "LOWER_ONLY", "ROUTES_NOT_MEASURED", "ROOMS_OUTSIDE",   # `more` keys; the lower reading's words
                     "ROOMS_BEYOND",                          # a `more` key: the rooms' slivers past the outline (GOD-174)
                 "ROOMS_OVERLAP", "LEAST",                # `more` keys: the floor rooms' outlines share (GOD-194)
                 "OVERLAP_SHARE",                         # a clause of ROOMS_OVERLAP_WORDS
                 "FLOOR_AT_SEVEN",                        # a reading's tag (GOD-201): rests_on words, never a reason
                 "FLOOR_AVERAGED",                        # the same, a door's averaging bound (#677 round 1)
                 "FLOOR_AVERAGED_TAKEN",                  # the same, the increase stated taken (#677 round 2)
                 "AREAS_OVER_NET",                        # AREAS_OVER on a net-only story (#677 round 2)
                 "FLOOR_AVERAGED_QUESTION",               # the averaged words' question (the sheets read it)
                 "DOOR_FLOOR_PHRASE",                     # a clause of DOOR_FLOOR_UNKNOWN's (round 3)
                 "FLOOR_NOT_MEASURED",                    # a clause of DOOR_FLOOR_UNKNOWN's (#677 round 1)
                 "ROOMS_ON_NO_STORY", "NO_STORY_OVERLAP", "NO_STORY_WHAT",   # a `more` key; a clause of the overlap's words (round 5)
                 "INCREASE_QUESTION", "AS_TABLE", "INCREASED", "INCREASE_TAKEN",   # the increase readings' names (GOD-140)
                 "STORY_COUNT", "REST_AT_GROSS", "TWO_GROSS", "DENSER",   # a story's count readings' names (rounds 5, 6 of #602)
                 "ONE_OUTSIDE", "MANY_OUTSIDE",          # ROOMS_OUTSIDE_WORDS' subject (outline_areas, GOD-173)
                 "PASSED_READINGS", "PASSED_OWN_READINGS",   # GOD-130: a passed-through room's readings' words
                 "PASSED_QUESTION", "PASSED_MUST", "PASSED_MAY",   # and names
                 "PASSED_SAME_READINGS",                         # GOD-190: the same rooms at either end: words
                 "MOST_AT_7",                                    # and both's most, said as _door_bounds works it out
                 "PASSED_SAME_QUESTION", "PASSED_LEAST", "PASSED_MOST",   # and names
                 "PASSED_OWN",                                 # a `more` key: the room's own load beside the sum
                 "PASSED_UNKNOWN"}                             # an aside to a room's own words (who passes unknown)
    defined = {k for k, v in vars(ol).items() if k.isupper() and isinstance(v, str)} - fragments
    assert defined == set(reasons), defined ^ set(reasons)
    corridor = {k: reasons[k] for k in ("CORRIDOR_NOT_RULED_OUT", "CORRIDOR_OTHER_LEVELS", "CORRIDOR_NO_STORY",
                                        "CORRIDOR_NO_FUNCTION", "CORRIDOR_STATED_CONTRADICTED",
                                        "CORRIDOR_STAIR_IN_IT")}
    for why, kind in corridor.values():
        heads = _asked_corridor(why)
        assert heads and not any(h.startswith(("Mark the", "Fix the model")) for h in heads), (why, heads)
        # the building's other-levels fact not stated: its own Revit mark (Gordium: Other levels reach corridors) is
        # the card to set (the Revit-fields PR for groups 4 and 5; before it, asked by hand); a load that is the
        # architect's to work out (other levels do reach the corridors, or the story's isn't known): by hand
        if kind == "mark":
            assert heads == ["Say whether another level's occupants reach the corridors"], (why, heads)
        elif kind == function:
            assert heads == ["Set the room's function"], (why, heads)
        else:
            assert any(h.startswith("Work out") for h in heads) and not any(h.startswith("Say whether") for h in heads), \
                (why, kind, heads)
        assert "is stated by the architect" not in why, why
    # round 2: every host is told the statement that settles it (the command line can state it), not only Revit's gap
    assert "say on the building that none do" in ol.CORRIDOR_NOT_RULED_OUT
    assert ol.OTHER_LEVELS in ol.CORRIDOR_NOT_RULED_OUT
    cases = [(w, kind) for k, (w, kind) in reasons.items() if k not in corridor] + [
        ("the room's floor area isn't measured", model),
        (ol.STORY_OPEN.format(names="k") + ol.STORY_FUNCTION, function),            # a room with no function
        (ol.STORY_OPEN.format(names="k") + ": " + ol.STORY_STATED, by_hand),       # one sent elsewhere
        (ol.DOOR_ROOMS_OPEN.format(names="k") + ol.STORY_FUNCTION, function),      # a door's room with no function
        (ol.DOOR_ROOMS_OPEN.format(names="k") + ": " + ol.LOAD_STATED, by_hand),   # one sent elsewhere
        # round 8: a name or value a reason quotes never reads as a mark ("Supermarket", a function "market")
        (ol.STORY_OPEN.format(names="Supermarket"), model), (ol.UNKNOWN.format(f="market"), model),
        (ol.CORRIDOR_FUNCTION.format(name="Landmark hall", f="business"), model),
        (ol.EXIT_FUNCTION.format(name="Bookmark stair", f="business"), model)]
    for why, kind in cases:
        heads = _asked(why)
        assert heads and not any(h.startswith("Mark the") for h in heads), (why, heads)
        assert any(h.startswith("Fix the model") for h in heads) == (kind == model), (why, kind, heads)
        assert ("Set the room's function" in heads) == (kind == function), (why, kind, heads)   # PR #191's mark
        assert "is stated by the architect" not in why, why     # round 6: never says it was stated
    # the reviewer's layout: a closet with no function, a storeroom behind it, off a kitchen: asked by hand
    desc = description([CORRIDOR, room("k", rect(10, 6.5, 20, 16.5), use="kitchen", lockable=False),
                        room("s13", rect(10, 17, 20, 27), use="closet", lockable=False),
                        room("st", rect(13, 27.5, 17, 30.5), use="accessory_storage", lockable=True)],
                       [EXIT, door("kc", (15, 6.25), (1, 0), ("k", "c")), door("s13", (15, 16.75), (1, 0), ("s13", "k")),
                        door("sts13", (15, 27.25), (1, 0), ("st", "s13"))])
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    closet = _space(parts, "s13")["not_measured"]["space_occupant_load"]
    assert "st egresses through it" in closet or closet.startswith("other rooms' egress passes through it")  # GOD-130
    assert not any(h.startswith(("Fix the model", "Mark the")) for h in _asked(closet)), closet


def _story_with_corridor(second_area=690.0):
    parts = {"story": [{"id": "L1", "measures": {"story_gross_floor_area": 1800.0}, "not_measured": {}}],
             "space": [{"id": "a", "name": "A", "within": "L1", "measures": {"space_floor_area": 690.0,
                                                                            "space_is_exit": False}, "not_measured": {}},
                       {"id": "b", "name": "B", "within": "L1", "measures": {"space_is_exit": False}, "not_measured": {}}],
             "corridor": [{"id": "c", "name": "C", "within": "L1", "measures": {}, "not_measured": {}, "more": {}}]}
    if second_area is not None:
        parts["space"][1]["measures"]["space_floor_area"] = second_area
    desc = {"rooms": [{"id": "a"}, {"id": "b"}, {"id": "c", "use": "corridor"}]}
    return parts, desc


def test_a_corridor_asks_the_rooms_functions_only_where_they_alone_wait():
    """Review round 1 of the corridor asks (P3): a story whose load waits on more than functions (a room's floor area
    not measured too) once had its corridor say the load 'isn't worked out until its rooms' functions are set' and
    ask only for them, though setting them wouldn't give it. Now only a story waiting on functions alone asks them;
    any other is by hand."""
    parts, desc = _story_with_corridor()
    occupant_load.apply(parts, desc, FACTORS, {occupant_load.OTHER_LEVELS: False})
    c = parts["corridor"][0]
    assert c["not_measured"]["corridor_occupant_load"] == occupant_load.CORRIDOR_NO_FUNCTION
    assert c["more"]["corridor_occupant_load"][occupant_load.FUNCTION_ROOMS] == ["a", "b"]
    parts, desc = _story_with_corridor(second_area=None)               # B's area not measured as well
    occupant_load.apply(parts, desc, FACTORS, {occupant_load.OTHER_LEVELS: False})
    c = parts["corridor"][0]
    assert c["not_measured"]["corridor_occupant_load"] == occupant_load.CORRIDOR_NO_STORY
    assert "corridor_occupant_load" not in c["more"]


def _corridor_story(placed=("s",), stair_is_exit=False, own_door_out=False, lobby=False, passage=False,
                    not_placed=False):
    """One story: a room A (690 sf, business), a stair room S, a corridor C with A's door and C's exterior exit door
    at discharge, S joined to C by a door (or a room separation line, `passage`), or through a lobby L with no door out
    (`lobby`); the routes placing other stories' occupants in `placed` (each door's other_levels); S with an exterior
    exit door of its own (`own_door_out`) or none; the stairs not placed (`not_placed`)."""
    other = {"rooms": list(placed), "placed": list(placed), "above": [["L2"]], "below": [], "unplaced": [],
             "one_way": True, "beside": []}

    def door(i, sides, kind=None):
        return {"id": i, "name": i, "within": "L1", "measures": {}, "not_measured": {},
                "more": {"sides": list(sides), "exit_kind": kind, "egress_through": {
                    "may": [], "must": [], "outside": [], **({"other_levels": other} if placed else {})}}}
    doors = [door("d1", ("a", "c")), door("d2", ("c", "outside"), "exterior_at_discharge")]
    passages = []
    if lobby:
        doors += [door("d3", ("s", "l")), door("d5", ("l", "c"))]
    elif passage:
        passages.append({"rooms": ["s", "c"], "line": []})
    else:
        doors.append(door("d3", ("s", "c")))
    if own_door_out:
        doors.append(door("d4", ("s", "outside"), "exterior_at_discharge"))
    holds = lambda v: {"not_measured": {"space_holds_stairs": "the stairs aren't placed"}, "measures": {}} \
        if not_placed else {"not_measured": {}, "measures": {"space_holds_stairs": v}}
    def space(i, name, area, exit_=False, stairs=False):
        h = holds(stairs)
        return {"id": i, "name": name, "within": "L1", "not_measured": h["not_measured"],
                "measures": {**h["measures"], "space_is_exit": exit_, **({"space_floor_area": area} if area else {})}}
    spaces = [space("a", "A", 690.0), space("s", "STAIR (S-1)", None, stair_is_exit, True)]
    if lobby:
        spaces.append(space("l", "L", None))
    parts = {"story": [{"id": "L1", "measures": {"story_gross_floor_area": 1800.0}, "not_measured": {}}],
             "space": spaces,
             "corridor": [{"id": "c", "name": "C", "within": "L1", "measures": {}, "not_measured": {}, "more": {}}],
             "means_of_egress_door": doors}
    desc = {"rooms": [{"id": "a", "function": "business"}, {"id": "s"}, {"id": "c", "use": "corridor"}]
            + ([{"id": "l"}] if lobby else []), "passages": passages}
    return parts, desc


def test_a_stated_no_the_model_contradicts_isnt_taken_for_that_corridor():
    """The 2026-12-21 correctness audit: the twelve-unit apartment states no other level's occupants reach its
    corridors, while the routes place Stair 2's (a room holding the stair, no door of its own outside) beside the first
    floor's corridor C-1; the corridor's load was still bounded by its own story's (0 to 21), so Table 1020.3 said
    "36 in needed" where 44 may apply. Where the routes show other stories' occupants may come into a corridor (a
    placed room reaching it by doors, passages or a lobby with no exterior exit door; a stair standing in it), the
    statement isn't taken there: the load isn't worked out, saying so as a may (its rows need review, never a pass on
    the story's bound). Review rounds 1 and 2: passages, lobbies and a stair in the corridor count; stairs not placed,
    a room with its own exterior exit door, or nothing placed leave the statement standing."""
    for kwargs, rooms in (({}, "STAIR (S-1)"), ({"passage": True}, "STAIR (S-1)"), ({"lobby": True}, "STAIR (S-1)"),
                          ({"stair_is_exit": True}, "STAIR (S-1)"),
                          ({"placed": ("c",), "stair_is_exit": True}, None)):
        parts, desc = _corridor_story(**kwargs)
        occupant_load.apply(parts, desc, FACTORS, {occupant_load.OTHER_LEVELS: False})
        c = parts["corridor"][0]
        assert c["not_measured"].get("corridor_occupant_load") == (
            occupant_load.CORRIDOR_STAIR_IN_IT if rooms is None else      # a stair standing in it (round 3)
            occupant_load.CORRIDOR_STATED_CONTRADICTED.format(rooms=rooms)), kwargs
        assert "corridor_occupant_load" not in c.get("readings", {}), kwargs
    for kwargs in ({"own_door_out": True}, {"not_placed": True}, {"placed": ()}):   # the statement stands: bounded
        parts, desc = _corridor_story(**kwargs)
        parts["space"][1]["measures"]["space_is_exit"] = True              # (no load of its own: the story's known)
        occupant_load.apply(parts, desc, FACTORS, {occupant_load.OTHER_LEVELS: False})
        c = parts["corridor"][0]
        assert [r["value"] for r in c["readings"]["corridor_occupant_load"]][0] == 0, kwargs
    # a corridor beyond one with no door out, joined by a room separation line (Revit's corridor in segments): the
    # walk goes on through C into C2, where the door out is (review round 3)
    parts, desc = _corridor_story()
    parts["means_of_egress_door"][1]["more"]["sides"] = ["c2", "outside"]
    parts["corridor"].append({"id": "c2", "name": "C2", "within": "L1", "measures": {}, "not_measured": {}, "more": {}})
    desc["rooms"].append({"id": "c2", "use": "corridor"})
    desc["passages"].append({"rooms": ["c", "c2"], "line": []})
    occupant_load.apply(parts, desc, FACTORS, {occupant_load.OTHER_LEVELS: False})
    assert [c["not_measured"].get("corridor_occupant_load") for c in parts["corridor"]] == \
        [occupant_load.CORRIDOR_STATED_CONTRADICTED.format(rooms="STAIR (S-1)")] * 2
    parts, desc = _corridor_story()                                  # not stated: asked, as before
    occupant_load.apply(parts, desc, FACTORS, {})
    assert parts["corridor"][0]["not_measured"]["corridor_occupant_load"] == occupant_load.CORRIDOR_NOT_RULED_OUT


# ---- the ceiling on a load not worked out (occupant_load._bounds; docs/decisions/2026-11-26_occupant_load_upper_bound.md)
STATED = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r", "loads_not_by_area": False,
          "occupied_outdoor_areas": False, "mezzanines": False}
ELSEWHERE_FUNCTIONS = {"assembly_fixed_seats", "bowling_center", "concentrated_business", "mall"}
NO_FACTS = ("loads_not_by_area", "occupied_outdoor_areas", "mezzanines")


def _story(gross=1800.0, areas=(690.0, 690.0), functions=(None, None)):
    """A story of the given gross floor area with spaces of these areas (none of them an exit), as the routes give
    them, and its description's rooms."""
    parts = {"story": [{"id": "L1", "measures": {"story_gross_floor_area": gross}, "not_measured": {}}],
             "space": [{"id": f"r{i}", "name": f"Room {i}", "within": "L1",
                        "measures": {"space_floor_area": a, "space_is_exit": False}, "not_measured": {}}
                       for i, a in enumerate(areas)]}
    desc = {"rooms": [{"id": f"r{i}", **({"function": f} if f else {})} for i, f in enumerate(functions)]}
    return parts, desc


def _ceilings(parts):
    return [(p.get("bounds") or {}).get(n) for p, n in [(parts["story"][0], "story_occupant_load")]
            + [(p, "space_occupant_load") for p in parts["space"]]]


def test_the_densest_factor_is_standing_space_and_no_function_with_a_factor_is_denser():
    """The proof's first step (1004.5, Table 1004.5, 1004.5.1): of every function the table gives a factor, the
    fewest square feet per occupant is 5 (Standing space 5 net), and 1004.5.1's increase stops at 7, so no function
    worked out from its area gives more than one occupant per 5 sq ft. The four the table sends elsewhere (fixed seats,
    1004.6, in any use; bowling lanes; concentrated business use, NY 1004.8's 'actual occupant load as approved'; a
    mall, 402.8.2) are the only ones without a factor, and all four are kept out by one stated fact, loads_not_by_area,
    whatever the building's groups (round 2: a fixed-seat classroom isn't assembly, and a live/work unit's business
    area is Group R-2, 508.5.2); stated on a room, any of them leaves its story with no ceiling."""
    assert occupant_load.densest(FACTORS) == 5
    assert [f for f, e in FACTORS["functions"].items() if e["factor"] == 5] == ["assembly_standing"]
    assert FACTORS["functions"]["assembly_standing"]["source"]["quote"] == "Standing space 5 net"
    assert {f for f, e in FACTORS["functions"].items() if e["factor"] is None} == ELSEWHERE_FUNCTIONS
    assert FACTORS["increase_cap"] == 7 and occupant_load.densest({"functions": {}, "increase_cap": 7}) == 7
    assert occupant_load.NO_FACTS == NO_FACTS
    assert not hasattr(occupant_load, "UNBOUNDED_GROUPS")       # no group is taken as a proof of what's inside it
    for fn in ELSEWHERE_FUNCTIONS:
        parts, desc = _story(functions=(fn, None))
        occupant_load.apply(parts, desc, FACTORS, STATED)
        assert _ceilings(parts) == [None, None, None], fn


@pytest.mark.parametrize("building, proven, hoped", [
    (STATED, 360, None),                                                           # 1,800 / 5
    ({**STATED, "sprinkler_system": "none"}, 360, None),                           # the sprinkler system: no matter
    *[({**STATED, "occupancy_groups": g}, 360, None)                               # the groups: no matter (round 2)
      for g in (["A-3"], ["B"], ["M"], ["F1"], None)],
    ({**STATED, "mezzanines": None}, None, (360, ["mezzanines"])),                 # 1004.2.2: never assumed none
    ({**STATED, "loads_not_by_area": None}, None, (360, ["loads_not_by_area"])),
    ({**STATED, "loads_not_by_area": "no"}, None, (360, ["loads_not_by_area"])),   # not yes or no: not stated
    ({**STATED, "occupied_outdoor_areas": None}, None, (360, ["occupied_outdoor_areas"])),
    ({}, None, (360, list(NO_FACTS))),
])
def test_the_ceiling_by_hand(building, proven, hoped):
    """The apartment's story by hand: 1,800 sq ft at one occupant per 5 sq ft is 360, proven only where the building
    states each fact the ceiling needs no (no area counted by seats, lanes or actual load, no occupied outdoor areas,
    no mezzanine), else what stating them would prove, naming the facts not stated."""
    parts, desc = _story()
    occupant_load.apply(parts, desc, FACTORS, building)
    for got in _ceilings(parts):
        assert got.get(occupant_load.BOUND) == proven
        stated = got.get(occupant_load.IF_STATED)
        if hoped:
            assert (stated[occupant_load.BOUND], stated["facts"]) == hoped
        else:
            assert stated is None


@pytest.mark.parametrize("fact", NO_FACTS)
def test_no_ceiling_where_a_room_could_hold_more_than_its_area_allows(fact):
    """The building stating an area counted by seats, lanes or actual load (1004.6, Table 1004.5's bowling row, 1004.8,
    402.8.2), outdoor areas the occupants use (1004.7 adds their load to the building's) or a mezzanine (1004.2.2 adds
    its people to a room on an adjacent level): no ceiling at all, and nothing to ask that would give one."""
    parts, desc = _story()
    occupant_load.apply(parts, desc, FACTORS, {**STATED, fact: True})
    assert _ceilings(parts) == [None, None, None]


@pytest.mark.parametrize("change", ["gross", "space", "unknown", "corridor"])
def test_no_ceiling_where_an_area_isnt_measured_or_a_function_isnt_the_tables(change):
    parts, desc = _story(functions=("no_such_function", None) if change == "unknown" else (None, None))
    if change == "gross":
        parts["story"][0]["measures"].pop("story_gross_floor_area")
        parts["story"][0]["not_measured"]["story_gross_floor_area"] = "no outline is given for it"
    elif change == "space":
        parts["space"][1]["not_measured"]["space_floor_area"] = "its outline isn't closed"
    elif change == "corridor":                        # a function on a corridor of the story counts too
        parts["corridor"] = [{"id": "c", "within": "L1", "measures": {}, "not_measured": {}}]
        desc["rooms"].append({"id": "c", "use": "corridor", "function": "assembly_fixed_seats"})
    occupant_load.apply(parts, desc, FACTORS, STATED)
    assert _ceilings(parts) == [None, None, None], change


def test_the_ceiling_takes_the_larger_area_and_rounds_up_to_a_whole_person():
    """A computed 49.5 is at least 50 persons (an occupant load is a number of persons: the finding on loads over
    500), so a rule asking fewer than 50 is never passed on it; and the spaces' areas added count where they are
    more than the story's gross floor area (rooms drawn past the exterior walls)."""
    parts, desc = _story(gross=247.5, areas=(200.0,), functions=(None,))
    occupant_load.apply(parts, desc, FACTORS, STATED)
    assert {c[occupant_load.BOUND] for c in _ceilings(parts)} == {50}
    parts, desc = _story(gross=100.0, areas=(300.0, 200.0))
    occupant_load.apply(parts, desc, FACTORS, STATED)
    assert {c[occupant_load.BOUND] for c in _ceilings(parts)} == {100}


def test_a_load_worked_out_keeps_its_own_value_and_no_ceiling():
    parts, desc = _story(functions=("classroom", "classroom"))                  # 690 / 20 each: one value
    occupant_load.apply(parts, desc, FACTORS, {**STATED, "occupant_load_increased": False})
    assert all("space_occupant_load" in p["measures"] and "bounds" not in p for p in parts["space"])
    assert "story_occupant_load" in parts["story"][0]["measures"] and "bounds" not in parts["story"][0]


def test_a_walk_over_every_function_never_puts_a_load_over_the_ceiling(apartment):
    """The ceiling is a true one on the apartment: for 60 seeded cases of a function (any of the table's with a
    factor) on each apartment, stair and corridor, rooms passed through or not, and 1004.5.1's increase stated or
    not, every value and reading of every space's and story's load is at most the ceiling the same building gives
    with no function stated at all (1,800 / 5 = 360, no mezzanine)."""
    bare = copy.deepcopy(apartment)
    for r in bare["rooms"]:
        r.pop("function", None)
    with_factor = sorted(f for f, e in FACTORS["functions"].items() if e["factor"] is not None)
    rng = random.Random(1005)
    for case in range(60):
        building = {**STATED, "sprinkler_system": rng.choice(("none", "nfpa_13", "nfpa_13r"))}
        increase = rng.choice((None, True, False))
        if increase is not None:
            building["occupant_load_increased"] = increase
        parts = _loads(bare, building)
        top = {p["id"]: ((p.get("bounds") or {}).get(n) or {}).get(occupant_load.BOUND)
               for p, n in [(s, "story_occupant_load") for s in parts["story"]]
               + [(p, "space_occupant_load") for p in parts["space"]]}
        assert set(top.values()) == {360}, top
        desc = copy.deepcopy(bare)
        for r in desc["rooms"]:
            if rng.random() < 0.85:
                r["function"] = rng.choice(with_factor)
            r["pass_through"] = rng.random() < 0.2
        got = _loads(desc, building)
        for p, n in [(s, "story_occupant_load") for s in got["story"]] + [(p, "space_occupant_load")
                                                                          for p in got["space"]]:
            assert all(v <= top[p["id"]] + EPS for v in _values(p, n)), (case, p["id"], _values(p, n))


@pytest.mark.parametrize("bad", [["X"], {"id": "X"}, 5, None, "SHARED", 7.5])
def test_a_room_id_that_isnt_one_rooms_text_leaves_every_load_unknown(apartment, bad):
    """A description room whose id isn't text (a list, a mapping, a number, none) or is another room's is never
    indexed, never a crash, and never quietly left out of a story's total: every load is not known (needs review),
    never one with a room missing."""
    desc = copy.deepcopy(apartment)
    room = next(r for r in desc["rooms"] if r.get("function"))
    room["id"] = next(r["id"] for r in desc["rooms"] if r is not room) if bad == "SHARED" else bad
    parts = _routes(apartment)["parts"]                 # the routes as drawn: only the description's ids are odd
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    for s in parts["story"]:
        assert not _values(s, "story_occupant_load"), (bad, s["id"])
        assert "can't be read" in s["not_measured"]["story_occupant_load"]
    for p in parts["space"]:
        assert not _values(p, "space_occupant_load"), bad


def test_rooms_that_arent_a_list_are_never_a_crash():
    for bad in (5, True, "x", {"a": 1}):
        assert occupant_load.readable_rooms({"rooms": bad}) == ({}, False)
    assert occupant_load.readable_rooms({}) == ({}, True)


# ---- assembly seating on a story (BCNYS 1030.7, p.354 lines 50-51; 1030.9; 1030.13.1) -------------------------------

def test_the_assembly_functions_are_exactly_table_1004_5s_rows_under_its_assembly_heading():
    """Table 1004.5 prints "Assembly" on p.312, line 19, its rows on lines 20 to 27 (Gaming floors to Bowling centers),
    "Business areas" on line 28: the functions that name a room used for assembly purposes are those rows, read from
    the frozen table's own sources; the ones that may be an assembly use are among its other rows."""
    rows = load(NY / OCCUPANT_LOAD_FACTORS)["functions"]
    under = {f for f, v in rows.items() if v["source"]["page"] == 312 and 20 <= v["source"]["lines"][0] <= 27}
    assert set(occupant_load.ASSEMBLY_FUNCTIONS) == under
    assert set(occupant_load.ASSEMBLY_LIKE_FUNCTIONS) <= set(rows) - under and len(occupant_load.ASSEMBLY_LIKE_FUNCTIONS) == 7


@pytest.mark.parametrize("fn", sorted(FACTORS["functions"]))
def test_the_seating_and_the_buildings_assembly_spaces_read_one_list_of_assembly_functions(fn):
    """The assembly seating (1030.7: a story's travel measured along the aisles) and the building's assembly_spaces
    (code_scope.building_measures, section group 9h) read the same Table 1004.5 rows, as one list each (merging main
    into section group 9i found them written twice), so a row added to one is never missed by the other: a room
    stating a function may seat people exactly where the rooms say the building has, or may have, assembly spaces."""
    assert occupant_load.ASSEMBLY_FUNCTIONS is code_scope.ASSEMBLY_FUNCTIONS
    assert occupant_load.ASSEMBLY_LIKE_FUNCTIONS is code_scope.ASSEMBLY_LIKE_FUNCTIONS
    seen = code_scope.assembly_spaces_from_rooms({"rooms": [{"id": "r", "function": fn}]})
    assert occupant_load._may_seat({"function": fn}, FACTORS["functions"]) is (seen is not None), fn


_SEATING_PARTS = {}


def _seating_story(fn=None, use="other", more=None, building=None):
    r = room("r", rect(0, 0, 20, 15), use=use, **({"function": fn} if fn is not None else {}))
    desc = description([r, room("c", rect(-20, 15.5, 40, 23.5))],
                       [door("d", (10, 15.25), (1, 0), ("r", "c")),
                        door("w", (-20.25, 19.5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("e", (40.25, 19.5), (0, 1), ("c", "outside"), exit_id="B")])
    desc.update(more or {})
    if not _SEATING_PARTS:                          # a function or use changes no geometry: measured once (the
        _SEATING_PARTS["r"] = measure(desc)["parts"]   # seating reads each room's function and use from the description)
    parts = copy.deepcopy(_SEATING_PARTS["r"])
    occupant_load.assembly_seating(parts, desc, FACTORS, building)
    story = parts["story"][0]
    assert all(p["measures"][occupant_load.SEATING_SPACE] == story["measures"][occupant_load.SEATING_STORY]
               for p in parts["space"])
    return story["measures"][occupant_load.SEATING_STORY]


@pytest.mark.parametrize("fn", sorted(FACTORS["functions"]) + [None, "not a function"])
def test_a_story_may_seat_people_served_by_aisles_unless_every_room_states_another_function(fn):
    """1030.7 (p.354, lines 50-51): "Where aisles are provided for seating, the distance shall be measured along the
    aisles and aisle accessways without travel over or on the seats", fixed seats or loose (1030.9: aisles wherever
    seats, tables or displays are; 1030.13.1: aisle accessways for seating at tables). A story with a room stating an
    Assembly function (a restaurant's assembly_unconcentrated among them), one that may be an assembly use, one
    that is none of the table's, or none at all may hold such seating; only rooms all stating the table's other
    functions rule it out. The corridor with no function holds none."""
    want = fn is None or fn not in FACTORS["functions"] or fn in occupant_load.ASSEMBLY_FUNCTIONS + \
        occupant_load.ASSEMBLY_LIKE_FUNCTIONS
    assert _seating_story(fn) is want, fn


def test_a_room_unseen_never_rules_seating_out():
    """An enclosed space with no room drawn in it, a room that can't be read, or a room no story holds may be such a
    room: every story may hold seating then, whatever the rooms read say."""
    assert _seating_story("business") is False
    assert _seating_story("business", more={"unknown_spaces": [{"id": "u", "name": "Enclosed area"}]}) is True
    _seating_story("business")
    base = _SEATING_PARTS["r"]                      # the same rooms: r and the corridor c
    for extra in ({"id": "ghost", "name": "ghost"}, "not a room", {"id": 7}):     # placed nowhere, or unreadable
        parts = copy.deepcopy(base)
        occupant_load.assembly_seating(parts, _seating_desc_with_extra(extra), FACTORS)
        assert all(s["measures"][occupant_load.SEATING_STORY] is True for s in parts["story"]), extra
        assert all(p["measures"][occupant_load.SEATING_SPACE] is True for p in parts["space"]), extra
    parts = copy.deepcopy(base)
    parts["space"].append({"id": "lost", "measures": {}, "not_measured": {}})     # a space no story holds
    occupant_load.assembly_seating(parts, _seating_desc_with_extra(None), FACTORS)
    assert parts["space"][-1]["measures"][occupant_load.SEATING_SPACE] is True
    for use in occupant_load.SUPPORT_USES:                  # a closet or toilet with no function: no seats
        assert _seating_story(None, use=use) is (use not in occupant_load.SUPPORT_USES)


def _seating_desc_with_extra(extra):
    desc = description([room("r", rect(0, 0, 20, 15), use="other", function="business"),
                        room("c", rect(-20, 15.5, 40, 23.5))],
                       [door("d", (10, 15.25), (1, 0), ("r", "c")),
                        door("w", (-20.25, 19.5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("e", (40.25, 19.5), (0, 1), ("c", "outside"), exit_id="B")])
    if extra is not None:
        desc["rooms"].append(extra)
    return desc


def test_the_apartments_stories_seat_no_one_served_by_aisles(apartment):
    """The four-unit apartment: its apartments state residential, its stairs are exits and its corridors state no
    function, so neither story may hold seating served by aisles; with one apartment's function left out, its story
    may (the room may be anything)."""
    parts = _loads(apartment)
    assert {s["id"]: s["measures"][occupant_load.SEATING_STORY] for s in parts["story"]} == {"L1": False, "L2": False}
    desc = copy.deepcopy(apartment)
    next(r for r in desc["rooms"] if r["id"] == "L2N").pop("function")
    parts = _loads(desc)
    assert {s["id"]: s["measures"][occupant_load.SEATING_STORY] for s in parts["story"]} == {"L1": False, "L2": True}


def test_a_building_stated_to_have_assembly_spaces_with_none_shown_may_seat_people_on_every_story():
    """Merging main into section group 9i (review, two skeptics): 9h's stated fact assembly_spaces (a room or space used
    for assembly purposes, whatever the group: 303.1.1, 303.1.2) says what a stated Group A says, that an assembly room
    exists, so where no room shows one, any room may be it, as for Group A: a Group B or R-2 building stating it, its
    rooms all business, never passes a travel or common-path row on travel measured across seats (1030.7). Stated
    false or not stated, the business story seats no one; with the assembly room shown, its business story neither."""
    for groups in (["B"], ["R-2"], None):
        building = {"assembly_spaces": True, "assembly_fixed_seating": False,
                    **({"occupancy_groups": groups} if groups else {})}
        assert _seating_story("business", building=building) is True, groups
        assert _seating_story("business", building={**building, "assembly_spaces": False}) is False, groups
    building = {"occupancy_groups": ["B"], "assembly_spaces": True}
    shown = copy.deepcopy(_SEATING_PARTS["r"])
    desc = _seating_desc_with_extra({"id": "dining", "name": "dining", "function": "assembly_unconcentrated"})
    shown["space"].append({"id": "dining", "within": "elsewhere", "measures": {}, "not_measured": {}})
    occupant_load.assembly_seating(shown, desc, FACTORS, building)
    assert shown["story"][0]["measures"][occupant_load.SEATING_STORY] is False      # the dining room is shown, elsewhere


@pytest.mark.parametrize("groups", [["A-1"], ["A-2"], ["A-3"], ["A-4"], ["A-5"], ["B", "A-3"]])
def test_a_building_stated_group_a_with_no_assembly_room_shown_may_seat_people_on_every_story(groups):
    """Review round 1 (P2): Group A is an assembly use (303.1 to 303.6), so a building stated Group A has a room used
    for assembly purposes (1030.1); where no room states an Assembly function or one that may be an assembly use (a
    lecture hall stated a classroom, every room stated business), that room isn't shown and any room may be it. Stated
    another group, a story of business rooms seats no one; Group A with a dining room stated, a business story beside
    it doesn't either (the assembly room is shown)."""
    building = {"occupancy_groups": groups}
    for fn in ("business", "classroom", "residential"):
        assert _seating_story(fn, building=building) is True, (groups, fn)
    assert _seating_story("business", building={"occupancy_groups": ["B"]}) is False
    assert _seating_story("business", building={"occupancy_groups": ["R-2", "M"]}) is False
    assert _seating_story("business", building={}) is False
    shown = copy.deepcopy(_SEATING_PARTS["r"])
    desc = _seating_desc_with_extra({"id": "dining", "name": "dining", "function": "assembly_unconcentrated"})
    shown["space"].append({"id": "dining", "within": "elsewhere", "measures": {}, "not_measured": {}})
    occupant_load.assembly_seating(shown, desc, FACTORS, building)
    assert shown["story"][0]["measures"][occupant_load.SEATING_STORY] is False      # the dining room is shown, elsewhere


@pytest.mark.parametrize("fn", ["assembly_unconcentrated", "business", "residential"])
def test_an_exit_stating_a_function_may_seat_people(fn):
    """Review round 3 (P2): a room the routes take for an exit (an exit enclosure's or passageway's door enters it) yet
    stating a function is a room whose use isn't known (EXIT_FUNCTION); it was ruled out as seating, so a dining room
    mis-marked an exit passed its story's travel. Now it may seat people, whatever the function; an exit stating none
    still doesn't."""
    parts = copy.deepcopy(_SEATING_PARTS.get("r") or measure(_seating_desc_with_extra(None))["parts"])
    space = next(p for p in parts["space"] if p["id"] == "r")
    space["measures"]["space_is_exit"] = True
    desc = _seating_desc_with_extra(None)
    desc["rooms"][0]["function"] = fn
    occupant_load.assembly_seating(parts, desc, FACTORS)
    assert parts["story"][0]["measures"][occupant_load.SEATING_STORY] is True
    desc["rooms"][0].pop("function")
    parts2 = copy.deepcopy(parts)
    occupant_load.assembly_seating(parts2, desc, FACTORS)
    assert parts2["story"][0]["measures"][occupant_load.SEATING_STORY] is False



def test_a_porch_is_no_room_of_the_loads_so_it_never_hides_a_room_unseen():
    """Rooms that are outdoors (model_measurement/routes/outdoor.py): the loads read the rooms the routes read, so a
    porch drawn as a room is neither a room with a load nor a room left unplaced, which made every story's seating
    possible (a room unseen may seat people) and its travel rows need review. The living room's load is its own."""
    rooms = [room("liv", rect(0, 0, 20, 20), use="other", function="business", name="Living room"),
             room("e", rect(20.5, 0, 28.5, 20), use="other", name="Porch")]
    doors = [door("front", (-0.25, 10), (0, 1), ("liv", "outside"), exit_id="A"),
             door("in", (20.25, 10), (0, 1), ("liv", "e"))]
    law = {"scope": code_scope.BUILDING, "folder": str(NY), "rules": []}
    desc = description(rooms, doors)
    desc["story_outlines"] = [{"level": "L1", "outer": rect(-0.5, -0.5, 20.5, 20.5), "inner": rect(0, 0, 20, 20)}]
    # (GOD-130: the porch's people may come in through the living room (1004.7) unless the building says no outdoor
    # area is occupied: stated so here, the living room's load is its own)
    desc["building"] = {"occupied_outdoor_areas": False, "mezzanines": False}
    got = egress._measured(law, desc, {})
    story = got["parts"]["story"][0]
    assert story["measures"][occupant_load.SEATING_STORY] is False
    assert [p["id"] for p in got["parts"]["space"]] == ["liv"]
    assert _values(got["parts"]["space"][0], "space_occupant_load") == pytest.approx([400 / 150, 400 / 7])
    assert _values(story, "story_occupant_load") == pytest.approx([400 / 150, 400 / 7])


def test_a_porch_is_never_an_exit_enclosure_for_the_stairs_on_it(monkeypatch):
    """Review round 2: a flight standing on a porch read its room's exit enclosure as not worked out (the porch is no
    space of the routes); a room read as outdoors is handed to the stairs as no exit."""
    seen = {}
    monkeypatch.setattr(egress.stair_rooms, "apply", lambda stairs, interior, spaces: seen.update(spaces=spaces))
    rooms = [room("liv", rect(0, 0, 20, 20), use="other", function="business", name="Living room"),
             room("e", rect(20.5, 0, 28.5, 20), use="other", name="Porch")]
    doors = [door("front", (-0.25, 10), (0, 1), ("liv", "outside"), exit_id="A"),
             door("in", (20.25, 10), (0, 1), ("liv", "e"))]
    law = {"scope": code_scope.BUILDING, "folder": str(NY), "rules": [{"id": "t.stair", "for_each": "stair"}]}
    egress._measured(law, {**description(rooms, doors), "stairs": [], "guards": []}, {})
    assert {"id": "e", "measures": {"space_is_exit": False}} in seen["spaces"]


# ---- the occupant load each door serves (1004.2, 1010.1.2.1): the rooms whose egress passes through it ------------

def _door_floor(k1_fn="classroom", k2_fn="classroom", k1_size=20, second_exit=False):
    """model_measurement's test_routes_doors._floor (one story, no stair, ramp or ladder): k1 0 to 20 by 6.5 to
    6.5 + k1_size (classroom, 20 net per occupant), k2 20.5 to 40 by 6.5 to 26.5, a closet off k1, the exit in the
    corridor's south wall; a second exit B at its east end where asked."""
    import test_routes_doors as doors
    desc = doors._floor()
    desc["rooms"][1]["floor"] = [list(p) for p in rect(0, 6.5, 20, 6.5 + k1_size)]
    desc["rooms"][3]["floor"] = [list(p) for p in rect(0, 7 + k1_size, 4, 10 + k1_size)]
    desc["doors"][3]["plan"]["centre"] = [2, 6.75 + k1_size]
    for r, fn in ((desc["rooms"][1], k1_fn), (desc["rooms"][2], k2_fn)):
        if fn is not None:
            r["function"] = fn
    if second_exit:
        desc["doors"].append(door("y", (40.25, 3), (0, 1), ("c", "outside"), exit_id="B"))
    return desc


NO_MEZZANINE_OR_OUTDOORS = {"occupant_load_increased": False, "mezzanines": False, "occupied_outdoor_areas": False}


def _door_loads(desc, building=None):
    parts = measure(desc, ground={"flat": 0.0})["parts"]     # (GOD-135: the way in shown above grade plane)
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS if building is None else building)
    return {d["id"]: d for d in parts["means_of_egress_door"]}


def test_each_doors_load_is_the_rooms_whose_egress_passes_through_it():
    """By hand (classroom, 20 sq ft net each): k1 400 / 20 = 20, with the closet it serves (no load of its own);
    k2 390 / 20 = 19.5; the exit door both, 39.5; the closet's door none."""
    got = _door_loads(_door_floor())
    assert _values(got["d1"], "moe_door_occupant_load") == pytest.approx([20])
    assert _values(got["d2"], "moe_door_occupant_load") == pytest.approx([19.5])
    assert _values(got["x"], "moe_door_occupant_load") == pytest.approx([39.5])
    assert _values(got["dc"], "moe_door_occupant_load") == pytest.approx([0])


def test_with_two_exits_a_door_is_two_readings_the_least_and_the_most_it_serves():
    """Exit B at the corridor's east end: no room must leave by A's door, every room may: 0 and 39.5."""
    x = _door_loads(_door_floor(second_exit=True))["x"]
    assert _values(x, "moe_door_occupant_load") == pytest.approx([0, 39.5])
    assert x["not_measured"]["moe_door_occupant_load"].startswith("given as two readings (0, the rooms")


def test_a_room_whose_load_isnt_worked_out_leaves_every_door_it_may_pass_unmeasured():
    """k2 with no function: its door's load and the exit door's aren't worked out (never 20 alone); k1's is."""
    got = _door_loads(_door_floor(k2_fn=None))
    for k in ("d2", "x"):
        assert not _values(got[k], "moe_door_occupant_load"), k
        assert got[k]["not_measured"]["moe_door_occupant_load"] == (occupant_load.DOOR_ROOMS_OPEN.format(names="k2")
                                                                    + occupant_load.STORY_FUNCTION)
    assert _values(got["d1"], "moe_door_occupant_load") == pytest.approx([20])


def test_1010_1_2_1_passes_a_door_swinging_against_egress_under_50_and_fails_it_at_50_or_more():
    """k1's door swinging into k1 (against egress travel, which goes into the corridor): at 20 it may (1010.1.2.1
    asks the swing only at 50 or more); k1 55 ft deep, 1,100 / 20 = 55: it must, and it fails."""
    from rule_format import parts as rule_parts
    from rule_format.place import place
    from rule_format.published import frozen
    from rule_format.rulebook import joined_rulebook
    ithaca = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    folder, book = next((f, b) for f, b in place(ithaca).inherited_rulebooks() if f.name == "new_york_state_building")
    published = frozen(folder, book)
    rule = next(r for r in joined_rulebook(book, published["book"])["rules"]
                if r["id"] == "general.bc_1010_1_2_1_direction_of_swing")
    allowed = {**ALLOWED, **published["kinds"]}
    building = {"occupancy_group": "B", "occupied_outdoor_areas": False}
    for size, want in ((20, "pass"), (55, "fail")):
        desc = _door_floor(k1_size=size)
        desc["doors"][1].update(swings_into="k1", operation="side_hinged")
        d1 = _door_loads(desc)["d1"]
        assert d1["measures"]["moe_door_swings_with_egress"] is False and d1["measures"]["moe_door_swinging"] is True
        load = _values(d1, "moe_door_occupant_load")
        assert load == pytest.approx([size * 20 / 20])
        values = {**building, **d1["measures"], "moe_door_occupant_load": float(load[0])}
        assert rule_parts.part_outcome(rule, values, allowed) == want, size


def test_a_mezzanine_or_an_outdoor_area_not_ruled_out_leaves_a_doors_load_unmeasured():
    """Review round 1 (PR #329): a mezzanine's occupants add to the room below (1004.2.2), an occupied outdoor area's
    to the egress it comes in through (1004.7, a door to outside that isn't an exit): unless the building states it
    has neither, a door's load isn't the rooms' alone."""
    got = _door_loads(_door_floor(), {"occupant_load_increased": False})
    assert all(d["not_measured"]["moe_door_occupant_load"] == occupant_load.DOOR_MEZZANINE for d in got.values())
    desc = _door_floor()
    desc["doors"].append(door("bal", (40.25, 16), (0, 1), ("k2", "outside")))
    got = _door_loads(desc, {"occupant_load_increased": False, "mezzanines": False})
    for k in ("d2", "x"):
        assert got[k]["not_measured"]["moe_door_occupant_load"] == occupant_load.DOOR_OUTDOOR.format(names="k2"), k
    assert _values(got["d1"], "moe_door_occupant_load") == pytest.approx([20])
    got = _door_loads(desc)                         # none occupied: the door out a way out, the corridor's may cross k2
    assert _values(got["d2"], "moe_door_occupant_load") == pytest.approx([0, 39.5])


def test_a_doors_most_takes_the_storys_area_outside_its_rooms_where_it_leaves_a_gross_room_out():
    """Review round 2 (PR #329): a corridor c 0 to 100 by 0 to 45 (4,500 sq ft) with the exit x; k1 3,000 sq ft of
    business (150 gross) opening into it; k2 2,970 sq ft of business with its own exit, no door to c; the story's
    gross 10,550 (its outline). The corridor's and walls' area (10,550 - 3,000 - 2,970 - 4,500 = 80 beside the
    corridor, and the corridor's 4,500: what no room's function holds) may all be k1's share: the exit's most at
    least (3,000 + 4,500 + 80) / 150 = 50.5, never the 35.3 a share spread over k2 too gave."""
    desc = description(
        [room("c", rect(0, 0, 100, 45)), room("k1", rect(0, 45.5, 60, 95.5), use="other", lockable=False,
                                              function="business"),
         room("k2", rect(60.5, 45.5, 100, 120.69), use="other", lockable=False, function="business")],
        [door("x", (50, -0.25), (1, 0), ("c", "outside"), exit_id="A"),
         door("d1", (30, 45.25), (1, 0), ("k1", "c")),
         door("y", (100.25, 80), (0, 1), ("k2", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 121.19], [-0.5, 121.19]],
                               "inner": [[0, 0], [100, 0], [100, 120.69], [0, 120.69]]}]
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    x = next(d for d in parts["means_of_egress_door"] if d["id"] == "x")
    got = _values(x, "moe_door_occupant_load")
    assert got and max(got) >= 50.5 - 0.5, (got, x["not_measured"].get("moe_door_occupant_load"))


def test_a_doors_most_takes_the_rest_of_the_story_at_its_smallest_gross_factor_whatever_it_serves():
    """Review round 3 (PR #329): the round-2 layout with k2 a warehouse (500 gross) opening into the corridor instead
    of its own exit: the exit serves every room, yet the story's area outside the rooms may all be k1's (150): its
    most never under k1's own door's, and at least (3,000 + the rest) / 150 + 2,970 / 500."""
    desc = description(
        [room("c", rect(0, 0, 100, 45)), room("k1", rect(0, 45.5, 60, 95.5), use="other", lockable=False,
                                              function="business"),
         room("k2", rect(60.5, 45.5, 100, 120.69), use="other", lockable=False, function="warehouse")],
        [door("x", (50, -0.25), (1, 0), ("c", "outside"), exit_id="A"),
         door("d1", (30, 45.25), (1, 0), ("k1", "c")),
         door("d2", (80, 45.25), (1, 0), ("k2", "c"))])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 121.19], [-0.5, 121.19]],
                               "inner": [[0, 0], [100, 0], [100, 120.69], [0, 120.69]]}]
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    doors = {d["id"]: d for d in parts["means_of_egress_door"]}
    most = {k: max(_values(doors[k], "moe_door_occupant_load") or [0]) for k in ("x", "d1")}
    gross = parts["story"][0]["measures"]["story_gross_floor_area"]
    k2 = 39.5 * 75.19
    rest = gross - 3000 - k2 - 4500                  # the area outside every room
    assert most["x"] >= most["d1"] - 1e-9, most
    assert most["x"] >= (3000 + 4500 + rest) / 150 + k2 / 500 - 0.5, (most, gross)


def _outline_layout(inner_top: float) -> dict:
    """The round-2 layout (a corridor c with the exit x, k1 3,000 sq ft of business through d1, k2 2,970 sq ft of
    business with its own exit y), its outlines ending at `inner_top` ft."""
    desc = description(
        [room("c", rect(0, 0, 100, 45)), room("k1", rect(0, 45.5, 60, 95.5), use="other", lockable=False,
                                              function="business"),
         room("k2", rect(60.5, 45.5, 100, 120.69), use="other", lockable=False, function="business")],
        [door("x", (50, -0.25), (1, 0), ("c", "outside"), exit_id="A"),
         door("d1", (30, 45.25), (1, 0), ("k1", "c")),
         door("y", (100.25, 80), (0, 1), ("k2", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1",
                               "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, inner_top + 0.5], [-0.5, inner_top + 0.5]],
                               "inner": [[0, 0], [100, 0], [100, inner_top], [0, inner_top]]}]
    return desc


def test_a_room_outside_the_storys_outline_leaves_no_door_bound_and_no_share():
    """GOD-172: the story's gross floor area is its inner outline's; a room partly outside it isn't in that area, so the
    area left outside every room reads too small and a door's most (that area at the smallest gross factor) could
    undercount. Here the outline stops at 110 ft while k2 runs to 120.69 ft: the rooms still add up to less than the
    outline (10,470 of 11,000 sq ft), so the areas-over check alone doesn't catch it. The exit x serving k1 gets no
    bound, nor do k1 and k2 a share, each saying k2 lies outside; never a value."""
    desc = _outline_layout(110.0)
    parts = measure(desc)["parts"]
    story = parts["story"][0]
    assert story["more"].get(ROOMS_OUTSIDE) == ["k2"]
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    x = next(d for d in parts["means_of_egress_door"] if d["id"] == "x")
    assert not _values(x, "moe_door_occupant_load"), x
    why = x["not_measured"]["moe_door_occupant_load"]
    assert why.startswith("a room or enclosed space (k2) lies partly or wholly outside the story's inner outline"), why
    spaces = {s["id"]: s for s in parts["space"]}
    for k in ("k1", "k2"):
        assert "space_occupant_load" not in spaces[k]["measures"], k
        assert "outside the story's inner outline" in spaces[k]["not_measured"]["space_occupant_load"], k


def _wing_layout() -> dict:
    """The skeptics' wing (GOD-172 review): the outline 0..100 by 0..110 ft holds a corridor c with the exit x and k1
    through d1; beyond it, k3 and k4 (each with its own exit) stand either side of a 20 ft hall drawn as no room. The
    floor is 100 by 200 = 20,000 sq ft; the outline and the rooms outside it give 18,160, short by the hall."""
    desc = description(
        [room("c", rect(0, 0, 100, 45)), room("k1", rect(0, 45.5, 100, 110), use="other", lockable=False,
                                              function="business"),
         room("k3", rect(0, 110.5, 40, 200), use="other", lockable=False, function="business"),
         room("k4", rect(60, 110.5, 100, 200), use="other", lockable=False, function="business")],
        [door("x", (50, -0.25), (1, 0), ("c", "outside"), exit_id="A"),
         door("d1", (30, 45.25), (1, 0), ("k1", "c")),
         door("y3", (-0.25, 150), (0, 1), ("k3", "outside"), exit_id="B"),
         door("y4", (100.25, 150), (0, 1), ("k4", "outside"), exit_id="C")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 110.5], [-0.5, 110.5]],
                               "inner": [[0, 0], [100, 0], [100, 110], [0, 110]]}]
    return desc


def test_a_room_outside_the_outline_leaves_the_story_no_ceiling():
    """GOD-172's review: the story's ceiling (_bounds, which other stories' doors take as its most) used the outline's
    area; with rooms outside it the outline doesn't hold the floor, and nothing bounds a hall out there drawn as no
    room (the wing: 18,160 sq ft counted of 20,000), so no ceiling is set, stated facts or not."""
    for desc in (_outline_layout(110.0), _wing_layout()):
        parts = measure(desc)["parts"]
        story = parts["story"][0]
        assert story["more"].get(ROOMS_OUTSIDE)
        occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                                   "occupied_outdoor_areas": False})
        assert "story_occupant_load" not in (story.get("bounds") or {}), story.get("bounds")


def test_a_room_outside_the_outline_leaves_a_net_story_no_upper_reading_at_seven():
    """GOD-172's review: a story of net-factor rooms (classrooms) kept an upper reading, the floor at 1004.5.1's 7 sq
    ft, from the outline's area (the wing: 2,594 for 20,000 / 7 = 2,857): now its lower reading alone is said, never a
    value, with why."""
    desc = _wing_layout()
    for r in desc["rooms"]:
        if r["id"] in ("k1", "k3", "k4"):
            r["function"] = "classroom"
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"mezzanines": False, "occupied_outdoor_areas": False})
    story = parts["story"][0]
    assert not _values(story, "story_occupant_load"), story
    why = story["not_measured"]["story_occupant_load"]
    assert "outside the story's inner outline" in why, why
    # what is missing is the whole floor at 7 sq ft, never a share of gross-function rooms it has none of (#629's
    # review round 1)
    assert "the whole floor's reading at one occupant per 7 sq ft" in why and "gross-function" not in why, why
    unread = occupant_load._outside_words(OUTSIDE_UNREAD, net_only=True)
    assert unread.startswith(OUTSIDE_UNREAD) and "gross-function" not in unread, unread


def test_a_room_outside_the_outline_leaves_a_gross_story_no_count_from_the_area_outside_its_rooms():
    """Chain D (#629 merged over #602's story count): a story of gross-factor rooms (business) counts its rooms plus
    the area outside every room at the gross factor (_story_law); with rooms outside the inner outline that area reads
    too small, so no count is given from it, the increase stated not taken (so no other reading stands in): its lower
    reading alone, never a value, saying why. The round-2 layout: k2 runs past the outline, yet the rooms add up to
    less than it (10,470 of 11,000 sq ft), so the areas-over check alone wouldn't catch it."""
    desc = _outline_layout(110.0)
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    story = parts["story"][0]
    assert story["more"].get(ROOMS_OUTSIDE), story["more"]
    assert not _values(story, "story_occupant_load"), story
    why = story["not_measured"]["story_occupant_load"]
    assert "outside the story's inner outline" in why and "gross-function rooms' share" in why, why


def test_a_room_the_routes_dont_read_is_checked_against_the_outline_by_its_area_outline():
    """GOD-172: a room whose `floor` the host leaves out (something stands in it) has its area measured from its
    `area_outline`; lying partly outside the story's outline, it is named by that outline, as a room the routes read
    is, so no share is worked out. The same room inside the outline (the control) names none."""
    for top, named in ((110.0, ["k2"]), (120.69, None)):
        desc = _outline_layout(top)
        k2 = next(r for r in desc["rooms"] if r["id"] == "k2")
        k2["area_outline"], k2["floor"] = k2["floor"], None
        parts = measure(desc)["parts"]
        assert parts["story"][0]["more"].get(ROOMS_OUTSIDE) == named, top


def test_the_rooms_outside_are_the_diagonals_own_and_the_unread_rooms_beyond(monkeypatch):
    """#629's review round 1: the rooms named outside the outline are straight.outside_inner's (the diagonal's own
    check), never a second copy of it, plus the rooms the routes don't read: whatever outside_inner names is named."""
    from model_measurement.routes import straight
    real = straight.outside_inner
    seen = []
    monkeypatch.setattr(straight, "outside_inner", lambda story: seen.append(real(story)) or real(story) + ["zz"])
    parts = measure(_outline_layout(110.0))["parts"]
    named = parts["story"][0]["more"].get(ROOMS_OUTSIDE)
    assert seen and all(set(got) <= set(named) for got in seen) and "zz" in named and "k2" in named, named


def test_with_every_room_inside_the_outline_the_door_keeps_its_bound():
    """GOD-172's control: the same layout with the outline holding every room (to 120.69 ft): nothing is said outside,
    and the exit's most is the round-2 figure, at least (3,000 + 4,500 + the rest) / 150."""
    desc = _outline_layout(120.69)
    parts = measure(desc)["parts"]
    assert ROOMS_OUTSIDE not in parts["story"][0]["more"]
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    x = next(d for d in parts["means_of_egress_door"] if d["id"] == "x")
    got = _values(x, "moe_door_occupant_load")
    assert got and max(got) >= 50.5 - 0.5, (got, x["not_measured"].get("moe_door_occupant_load"))


SLIVER = 0.45 / 12         # ft: a room drawn 0.45 in past the inner outline, within straight.SLACK (0.5 in): held, never named


def _sliver_layout(east: float = 0.0, north: float = 0.0, trimmed: bool = False, k1="business", k2="business"):
    """The round-2 layout with the inner outline pulled in by `east` ft on the east wall and `north` ft on the north
    one, k2 still drawn to 100 by 120.69 ft (a sliver past it) or, `trimmed`, drawn to the outline itself."""
    desc = _outline_layout(120.69)
    right, top = 100 - east, 120.69 - north
    for r in desc["rooms"]:
        if r["id"] in ("k1", "k2"):
            r["function"] = k1 if r["id"] == "k1" else k2
    if trimmed:
        desc["rooms"] = [r if r["id"] != "k2" else room("k2", rect(60.5, 45.5, right, top), use="other",
                                                        lockable=False, function=k2) for r in desc["rooms"]]
        desc["doors"] = [d if d["id"] != "y" else door("y", (right + 0.25, 80), (0, 1), ("k2", "outside"), exit_id="B")
                         for d in desc["doors"]]       # its exit door in the wall it now meets
    desc["story_outlines"] = [{"level": "L1",
                               "outer": [[-0.5, -0.5], [right + 0.5, -0.5], [right + 0.5, top + 0.5], [-0.5, top + 0.5]],
                               "inner": [[0, 0], [right, 0], [right, top], [0, top]]}]
    return desc


def _sliver_loads(desc, building=NO_MEZZANINE_OR_OUTDOORS):
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, building)
    x = next(d for d in parts["means_of_egress_door"] if d["id"] == "x")
    return parts, _values(x, "moe_door_occupant_load")


@pytest.mark.parametrize("east, north, sliver", [
    # along the east wall: k2's 75 ft of it, and the corridor's 45 ft (no function: in no room's count)
    (SLIVER, 0.0, {"k2": 75.19 * SLIVER, "c": 45 * SLIVER}),
    (0.0, SLIVER, {"k2": 39.5 * SLIVER}),                       # the issue's: the north wall, k2's 39.5 ft of it
    # two sides, 0.3 in each: their corner 0.42 in out, within the slack too (0.45 in on both puts it 0.64 in out:
    # named outside, as the diagonal's own check names it)
    (0.3 / 12, 0.3 / 12, {"k2": (75.19 + 39.5 - 0.3 / 12) * 0.3 / 12, "c": 45 * 0.3 / 12})])
def test_a_rooms_sliver_past_the_outline_counts_as_if_it_were_drawn_to_the_outline(east, north, sliver):
    """GOD-174: a room drawn up to straight.SLACK past the story's inner outline isn't named outside it, yet its area
    (its whole outline) holds the sliver the gross floor area doesn't, so the area outside every room read short by it
    and the exit x's most (that area at the smallest gross factor) a sliver short. The sliver is now given (the
    routes' ROOMS_BEYOND, by room) and added back: the exit's most is the same as with k2 drawn to the outline."""
    over, most = _sliver_loads(_sliver_layout(east, north))
    story = over["story"][0]
    assert ROOMS_OUTSIDE not in story["more"], story["more"]
    assert story["more"][ROOMS_BEYOND] == {k: pytest.approx(v, rel=1e-6) for k, v in sliver.items()}, story["more"]
    trim, most_trim = _sliver_loads(_sliver_layout(east, north, trimmed=True))
    assert "k2" not in (trim["story"][0]["more"].get(ROOMS_BEYOND) or {})
    assert most and max(most) == pytest.approx(max(most_trim), abs=1e-9), (most, most_trim)
    assert max(most) > 50.5


def test_where_the_slivers_cant_be_worked_out_no_share_is_given(monkeypatch):
    """GOD-174: where the rooms' slivers past the outline can't be measured (the shapes can't be compared), the area
    outside every room isn't known, so it is said as a room outside the outline can't be told (no share, no door
    bound), never the sliver taken as none."""
    import model_measurement.routes as routes

    def broken(*_):
        raise ValueError("shapes")
    monkeypatch.setattr(routes, "_beyond_outline", broken)
    parts, most = _sliver_loads(_sliver_layout(0.0, SLIVER))
    assert parts["story"][0]["more"].get(ROOMS_OUTSIDE) == OUTSIDE_UNREAD and not most, (most, parts["story"][0]["more"])


def test_a_room_wholly_inside_the_outline_gives_no_sliver_and_its_doors_most_is_unchanged():
    """GOD-174's control: the outline holding every room exactly (to 120.69 ft): no sliver is given, and the exit's most
    is the story's area outside every room at 150 sq ft plus k1's and the corridor's, as before."""
    parts, most = _sliver_loads(_outline_layout(120.69))
    story = parts["story"][0]
    assert ROOMS_BEYOND not in story["more"], story["more"]
    gross = story["measures"]["story_gross_floor_area"]
    rest = gross - 3000 - 39.5 * 75.19 - 4500
    assert max(most) == pytest.approx((3000 + 4500 + rest) / 150, abs=0.05), most


def test_a_net_rooms_sliver_keeps_the_storys_count_and_a_gross_rooms_share_never_under_the_outlines():
    """GOD-174 for the story's count (_story_law) and a gross-factor room's share: k2 a reading room (50 sq ft net)
    drawn 0.45 in past the east wall, k1 an airport waiting area (15 sq ft gross), the increase stated not taken. The
    reading room's own area is the law's (its whole outline), and the gross floor area outside it is the outline less
    its area inside: k1's share and the story's count are never under the same story with k2 drawn to the outline
    (before, the 2.8 sq ft sliver came off the area the waiting area's 15 sq ft factor counts)."""
    kw = {"k1": "airport_waiting", "k2": "library_reading_room"}
    over, _ = _sliver_loads(_sliver_layout(SLIVER, **kw))
    trim, _ = _sliver_loads(_sliver_layout(SLIVER, trimmed=True, **kw))
    assert over["story"][0]["more"].get(ROOMS_BEYOND), over["story"][0]["more"]
    k1, k1_trim = _space(over, "k1"), _space(trim, "k1")
    assert max(_values(k1, "space_occupant_load")) == pytest.approx(max(_values(k1_trim, "space_occupant_load")),
                                                                     abs=1e-9)
    story, story_trim = (_values(p["story"][0], "story_occupant_load") for p in (over, trim))
    assert story and story_trim, (over["story"][0]["not_measured"], trim["story"][0]["not_measured"])
    assert min(story) >= min(story_trim) - 1e-9 and max(story) >= max(story_trim) - 1e-9, (story, story_trim)
    # the reading room's sliver stays in its own count (50 sq ft each), the rest of the floor as the outline's
    assert min(story) == pytest.approx(min(story_trim) + 75.19 * SLIVER / 50, abs=1e-6), (story, story_trim)


@pytest.mark.parametrize("east, north", [(SLIVER, 0.0), (0.0, SLIVER)])
def test_one_gross_rooms_sliver_never_shrinks_another_gross_rooms_share(east, north):
    """GOD-174 review round 1: k1 and k2 both business (gross), k2 drawn 0.45 in past the outline. The gross rooms
    share the floor by their areas inside the outline, so k1's most (its share of the corridors and walls) is the same
    as with k2 drawn to the outline, never under it (40.417 for 40.436 when k2's whole area divided the share)."""
    over, _ = _sliver_loads(_sliver_layout(east, north))
    trim, _ = _sliver_loads(_sliver_layout(east, north, trimmed=True))
    assert over["story"][0]["more"].get(ROOMS_BEYOND, {}).get("k2")
    got, want = (max(_values(_space(p, "k1"), "space_occupant_load")) for p in (over, trim))
    assert got == pytest.approx(want, abs=1e-9), (got, want)
    # the floor k1 shares: the outline's, with the corridor's sliver (no factor of its own: more floor to share) and
    # k2 at the outline (round 2 of #665)
    story = over["story"][0]
    past, gross = story["more"][ROOMS_BEYOND], story["measures"]["story_gross_floor_area"]
    a1, a2 = (_space(over, k)["measures"]["space_floor_area"] for k in ("k1", "k2"))
    assert got == pytest.approx(a1 * (gross + past.get("c", 0.0)) / (a1 + a2 - past["k2"]) / 150, abs=1e-9), got
    k2, k2_trim = (max(_values(_space(p, "k2"), "space_occupant_load")) for p in (over, trim))
    assert k2 >= k2_trim - 1e-9, (k2, k2_trim)


def test_a_room_filling_the_outline_but_for_its_sliver_still_has_its_doors_bound():
    """GOD-174 review round 1: whether the rooms add up to more than the story is asked of their areas inside its
    outline. One business room k, 100 by 50 ft, fills a story whose east wall's inside face is 0.45 in short of it: its
    whole outline is over the gross floor area by the sliver alone, yet inside the outline it fits, so its exit keeps
    its bound (k's own area at 150 sq ft, nothing outside it but the sliver's own), never "the rooms add up to more"."""
    right = 100 - SLIVER
    desc = description([room("k", rect(0, 0, 100, 50), use="other", lockable=False, function="business")],
                       [door("x", (50, -0.25), (1, 0), ("k", "outside"), exit_id="A")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [right + 0.5, -0.5], [right + 0.5, 50.5],
                                                        [-0.5, 50.5]],
                               "inner": [[0, 0], [right, 0], [right, 50], [0, 50]]}]
    parts, most = _sliver_loads(desc)
    story = parts["story"][0]
    assert ROOMS_OUTSIDE not in story["more"] and story["more"].get(ROOMS_BEYOND), story["more"]
    assert story["measures"]["story_gross_floor_area"] < 5000, story["measures"]
    assert most and max(most) == pytest.approx(5000 / 150, abs=1e-6), (most, parts["means_of_egress_door"])
    # the story is never counted under its one room (review round 2 of #665: 33.32 for the room's 33.33)
    k = min(_values(_space(parts, "k"), "space_occupant_load"))
    assert min(_values(story, "story_occupant_load")) >= k - 1e-9, (_values(story, "story_occupant_load"), k)


def test_a_one_factor_storys_count_is_its_floor_out_to_the_rooms_lines():
    """GOD-174: which line is off, a room's drawn 0.3 in past the outline or the wall's, can't be told, so a story of one
    gross factor (business) and no net rooms counts its gross floor area and every sliver past it (the corridor's and
    k2's) at 150 sq ft: never under the outline's own count, nor under its rooms' (review round 2 of #665)."""
    over, _ = _sliver_loads(_sliver_layout(0.3 / 12, 0.3 / 12))
    story = over["story"][0]
    gross = story["measures"]["story_gross_floor_area"]
    past = story["more"].get(ROOMS_BEYOND)
    assert past and set(past) == {"c", "k2"}, past
    assert _values(story, "story_occupant_load") and min(_values(story, "story_occupant_load")) == pytest.approx(
        (gross + sum(past.values())) / 150, abs=1e-6), (_values(story, "story_occupant_load"), gross)


@pytest.mark.parametrize("building", [NO_MEZZANINE_OR_OUTDOORS, {"mezzanines": False, "occupied_outdoor_areas": False}])
def test_a_story_is_never_counted_under_its_own_room_or_door_where_a_room_is_drawn_past_the_wall(building):
    """Review round 2 of #665 (skeptic): one business room k, 100 by 50 ft, on a story 60 ft deep whose east wall's
    inside face is 0.45 in short of k. A story counted from the outline alone (39.985; 856.82 at 7 sq ft) came out
    under k's own most (40.0) and its exit door's (857.09 at 7 sq ft): the story's floor reaches the rooms' lines, so
    neither is ever over it, the increase ruled out or not."""
    right = 100 - SLIVER
    desc = description([room("k", rect(0, 0, 100, 50), use="other", lockable=False, function="business")],
                       [door("x", (50, -0.25), (1, 0), ("k", "outside"), exit_id="A")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [right + 0.5, -0.5], [right + 0.5, 60.5],
                                                        [-0.5, 60.5]],
                               "inner": [[0, 0], [right, 0], [right, 60], [0, 60]]}]
    parts, most = _sliver_loads(desc, building)
    story = max(_values(parts["story"][0], "story_occupant_load"))
    k = max(_values(_space(parts, "k"), "space_occupant_load"))
    assert story >= k - 1e-9 and story >= max(most) - 1e-9, (story, k, most)
    # k is the story's only room: with the wall's line the one off, its most (the increase ruled out) is the whole
    # floor's at 150 sq ft, out to its line
    if building.get("occupant_load_increased") is False:
        assert k == pytest.approx(story, abs=1e-9), (k, story)


def test_the_storys_ceiling_takes_the_floor_out_to_the_rooms_lines():
    """GOD-174 review round 3 of #665: the story's ceiling (_bounds, the floor at the densest factor, set where its load
    isn't worked out) takes every room's sliver past the outline as floor too, never the outline's area alone (one
    person under it here: k1 has no function, so the story's load waits; k2 standing space, 5 sq ft, 0.45 in past)."""
    desc = _sliver_layout(SLIVER, 0.0, k2="assembly_standing")
    for r in desc["rooms"]:
        if r["id"] == "k1":
            r.pop("function", None)
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    story = parts["story"][0]
    gross, past = story["measures"]["story_gross_floor_area"], story["more"][ROOMS_BEYOND]
    areas = sum(s["measures"]["space_floor_area"] for s in parts["space"])
    bound = story["bounds"]["story_occupant_load"]
    got = (bound.get(occupant_load.BOUND) or bound[occupant_load.IF_STATED])
    got = got if isinstance(got, (int, float)) else got[occupant_load.BOUND]
    want = math.ceil(max(gross + sum(past.values()), areas) / 5 - 1e-9)
    assert got == want and want > math.ceil(max(gross, areas) / 5 - 1e-9), (got, want, gross, past, areas)


def _vestibule_story(**marks):
    """A corridor with its exit, a library room, and a stair S off the corridor whose foot opens into a 75 sq ft
    vestibule v marked Gordium: Function Vestibule, with an exterior exit door of its own."""
    s = room("S", rect(10, 6.5, 20, 12), use="other", lockable=True)
    v = room("v", rect(10, 12.5, 20, 20), use="lobby", lockable=False, function="vestibule")
    v.update(marks)
    k = room("k", rect(20.5, 6.5, 30, 16.5), use="other", lockable=False, function="library_reading_room")
    return description([CORRIDOR, s, v, k], [
        EXIT, door("sc", (15, 6.25), (1, 0), ("c", "S"), exit_id="S", kind="exit_enclosure"),
        door("sv", (15, 12.25), (1, 0), ("S", "v"), exit_id="S", kind="exit_enclosure"),
        door("vo", (15, 20.25), (1, 0), ("v", "outside"), exit_id="vo"),
        door("kc", (25, 6.25), (1, 0), ("k", "c"))])


def _only_its_floor_unknown(story):
    """GOD-197: this story has no outline and the 1004.5.1 increase isn't ruled out, so its whole floor at 7 sq ft
    isn't known: no count and no readings, its lower reading only (the library's 95 sq ft / 50 net = 1.9), for that
    reason alone, never for the vestibule's sake."""
    why = story["not_measured"].get("story_occupant_load", "")
    assert "story_occupant_load" not in story["measures"], story["measures"]
    assert not story.get("readings", {}).get("story_occupant_load"), story.get("readings")
    assert why.startswith(occupant_load.NO_FLOOR_AT_SEVEN) and why.endswith("give 1.9, the lower reading)"), why
    assert "vestibule" not in why, why


def _outlined(desc):
    """The same story with its outline drawn (0 to 40 by 0 to 21 ft inside its walls): its floor is known."""
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [40.5, -0.5], [40.5, 21.5], [-0.5, 21.5]],
                               "inner": [[0, 0], [40, 0], [40, 21], [0, 21]]}]
    return desc


def _counted(story):
    """The story's load worked out (the library's, with the whole floor at 7 sq ft as a reading), never left open
    for the vestibule's sake."""
    assert story["measures"].get("story_occupant_load") is not None or story.get("readings", {}).get(
        "story_occupant_load"), story["not_measured"].get("story_occupant_load")


def test_a_vestibule_holds_no_load_of_its_own():
    """The coordinator (after #360): a room whose function is vestibule (Gordium: Function Vestibule) is a way out
    only, holding no occupant load of its own, as a corridor holds none; never an unknown function leaving the story's
    load not worked out."""
    desc = _vestibule_story()
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, None)
    said = _space(parts, "v")["not_measured"]["space_occupant_load"]
    # GOD-130: the library's occupants may leave through the stair into the vestibule, so its 1004.2 load carries
    # theirs (summed as a door's; here waiting on the mezzanine fact): never 0 for want of its own
    assert "a vestibule" in said or said.startswith("other rooms' egress passes through it (1004.2")
    (story,) = parts["story"]                     # the story's load worked out (the kitchen's), never left open
    # for want of the vestibule's function
    _only_its_floor_unknown(story)
    desc = _outlined(_vestibule_story())
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, None)
    _counted(parts["story"][0])                   # with its outline drawn, its load is worked out


def test_a_vestibule_neither_seats_nor_lifts_the_storys_ceiling():
    """The vestibule function's skeptic: a vestibule is none of Table 1004.5's functions, yet it is a way out only
    (as a corridor or a closet with no function): it rules no seating in (a room beside it stating a residential
    function rules it out as before) and leaves the story's floor-area ceiling proven, never dropping it."""
    for room_ in ({"function": "vestibule"}, {"function": "vestibule", "use": "lobby"}):
        assert occupant_load._may_seat(room_, FACTORS["functions"], vestibule=True) is False, room_
        assert occupant_load._may_seat(room_, FACTORS["functions"]) is True, room_   # not shown one: may seat
    parts, desc = _story(functions=(None, "vestibule"))
    occupant_load.apply(parts, desc, FACTORS, STATED)
    assert _ceilings(parts)[0].get(occupant_load.BOUND) == 360


def test_a_room_marked_vestibule_whose_other_marks_clash_holds_its_load_unknown():
    """A skeptic (the coordinator: before train 4): Function Vestibule zeroed the load of a kitchen, a sleeping room
    and a unit's room marked so, so a net-factor story's load read low (Table 1006.3.4(2)'s one exit at 49). A room
    marked vestibule whose use, sleeping, unit, lock or pass-through mark says otherwise is a clash: the story's load
    isn't worked out, saying so, and the room may seat people; only a clean vestibule holds none (a closet marked
    vestibule too: which it is isn't known)."""
    for marks in ({"use": "kitchen"}, {"use": "other"}, {"use": "closet"}, {"use": None, "sleeping": True},
                  {"use": None, "unit": "1A"}, {"use": "lobby", "unit": "2B"}, {"lockable": True}):
        v = room("v", rect(10, 6.5, 40, 36), use="lobby", lockable=False, function="vestibule")
        v.update(marks)
        k = room("k", rect(40.5, 6.5, 50, 16.5), use="other", lockable=False, function="library_reading_room")
        desc = description([CORRIDOR, v, k], [EXIT, door("vc", (15, 6.25), (1, 0), ("v", "c")),
                                              door("kc", (45, 6.25), (1, 0), ("k", "c"))])
        parts = measure(desc)["parts"]
        occupant_load.apply(parts, desc, FACTORS, None)
        (story,) = parts["story"]
        assert "story_occupant_load" not in story["measures"], marks
        assert not story.get("readings", {}).get("story_occupant_load"), marks
        assert "states the function vestibule" in story["not_measured"]["story_occupant_load"], marks
        assert occupant_load._may_seat(v, FACTORS["functions"]) is True, marks



def test_a_clean_vestibule_holds_no_load_only_behind_an_exit_within_its_size():
    """A skeptic (#371's occupant-load round): a 2,085 sq ft lobby marked vestibule, off a corridor and behind no
    exit, held no load, so a net-factor story read 45 against Table 1006.3.4(2)'s 49. A room marked vestibule holds
    none only with an exterior exit door of its own, a door from an exit stair into it, and at most 300 sq ft; else
    the story's load isn't worked out, saying why."""
    desc = _vestibule_story()
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, None)
    (story,) = parts["story"]
    _only_its_floor_unknown(story)
    outlined = _outlined(_vestibule_story())
    parts = measure(outlined)["parts"]
    occupant_load.apply(parts, outlined, FACTORS, None)
    _counted(parts["story"][0])
    for change, why in (("no door out", "no exterior exit door of its own"),
                        ("no stair door", "no door from an exit stair"), ("big", "at most 300 sq ft")):
        desc = _vestibule_story()
        if change == "no door out":
            desc["doors"] = [d for d in desc["doors"] if d["id"] != "vo"]
        elif change == "no stair door":
            for d in desc["doors"]:
                if d["id"] == "sv":
                    d.pop("exit_kind"), d.pop("exit_id")
        else:
            for r in desc["rooms"]:
                if r["id"] == "v":
                    r["floor"] = [list(p) for p in rect(10, 12.5, 40, 25)]
            for d in desc["doors"]:
                if d["id"] == "vo":
                    d["plan"]["centre"] = [15, 25.25]
        parts = measure(desc)["parts"]
        occupant_load.apply(parts, desc, FACTORS, None)
        (story,) = parts["story"]
        assert "story_occupant_load" not in story["measures"], change
        assert not story.get("readings", {}).get("story_occupant_load"), change
        assert why in story["not_measured"]["story_occupant_load"], (change, story["not_measured"])



def test_a_textbook_vestibule_as_revit_sends_it_holds_no_load():
    """#374 round 2 (skeptic B): Revit sends a textbook vestibule's stair door with no exit_id; the vestibule is
    still one (its only other door its marked door out), holding none; a door with no exit_id into a vestibule that
    has another door doesn't show it."""
    desc = _vestibule_story()
    for d in desc["doors"]:
        if d["id"] == "sv":
            d.pop("exit_id")
    assert occupant_load._vestibule_clash(next(r for r in desc["rooms"] if r["id"] == "v"), "v", desc, 75) == ""
    desc["doors"].append(door("vk", (20, 16), (0, 1), ("v", "k")))
    assert occupant_load._vestibule_clash(next(r for r in desc["rooms"] if r["id"] == "v"), "v", desc, 75)


def test_a_vestibule_beside_doors_that_arent_a_list_never_crashes():
    """#374 round 3 (skeptic B): the vestibule's check iterated a doors value that isn't a list and crashed; it is
    a clash instead (no door out shown)."""
    desc = _vestibule_story()
    v = next(r for r in desc["rooms"] if r["id"] == "v")
    for doors in (5, 5.0, True, {"a": 1}, [{"sides": [{"x": 1}, "v"]}]):
        desc["doors"] = doors
        assert occupant_load._vestibule_clash(v, "v", desc, 75)


def test_a_vestibule_whose_door_out_isnt_marked_holds_its_load_unknown():
    """Merge train 4 (#371 with #367's doors out derived from the model, round 6): a room marked vestibule holds no load
    only with an exterior exit door of its own marked so; a door straight outside left unmarked (which the routes may
    take as a stair's door out, derived from the model) is no such door, so the story's load isn't worked out."""
    desc = _vestibule_story()
    for d in desc["doors"]:
        if d["id"] == "vo":
            d.pop("exit_kind", None), d.pop("exit_id", None)
    parts = measure(desc, ground={"flat": 0})["parts"]
    occupant_load.apply(parts, desc, FACTORS, None)
    (story,) = parts["story"]
    assert "story_occupant_load" not in story["measures"]
    assert not story.get("readings", {}).get("story_occupant_load")
    assert "no exterior exit door of its own" in story["not_measured"]["story_occupant_load"], story["not_measured"]


@pytest.mark.parametrize("function, canonical", [("Residential", "residential"), (" Residential ", "residential"),
                                                 (" Commercial_Kitchen ", "commercial_kitchen"),
                                                 ("CLASSROOM", "classroom")])
def test_a_function_in_any_case_or_spacing_gives_its_listed_words_load(apartment, function, canonical):
    """fix/room-fields-normalised: every reader of the room's function reads it as the floor reads it (trimmed, lower
    case: model_measurement.routes.floor.function_of), so "Residential" gives residential's load, not "none of
    Table 1004.5's"; a word none of the list's still gives none (the apartment test above: needs review)."""
    def loads(f):
        desc = copy.deepcopy(apartment)
        for r in desc["rooms"]:
            if r.get("function"):
                r["function"] = f
        parts = _loads(desc, {"occupant_load_increased": False})
        return [(p["name"], p["measures"].get("space_occupant_load"), (p.get("readings") or {}).get("space_occupant_load"),
                 p["not_measured"].get("space_occupant_load")) for p in parts["space"] + parts["story"]]
    want = loads(canonical)
    assert loads(function) == want
    assert any(m is not None or r for _, m, r, _ in want)                # never vacuous: a load is worked out


@pytest.mark.parametrize("function", ["commercial kitchen", "Kitchenette", "residential unit"])
def test_a_function_none_of_the_lists_even_trimmed_gives_no_load(apartment, function):
    desc = copy.deepcopy(apartment)
    for r in desc["rooms"]:
        if r.get("function"):
            r["function"] = function
    parts = _loads(desc, {"occupant_load_increased": False})
    apt = next(p for p in parts["space"] if p["name"].startswith("Apartment"))
    assert _values(apt, "space_occupant_load") == []
    assert apt["not_measured"]["space_occupant_load"] == occupant_load.UNKNOWN.format(f=function)   # as typed
    assert "story_occupant_load" not in parts["story"][0]["measures"]


def test_a_vestibule_mark_in_any_case_is_read_as_the_floor_reads_it():
    """The floor read " Vestibule " as the vestibule (Room.function); the occupant loads read it as typed (a room with a
    load of its own). Now both read the vestibule, and every vestibule check (_vestibule_clash) still applies."""
    for f in (" Vestibule ", "VESTIBULE"):
        room_ = {"id": "v", "function": f, "use": "lobby", "sleeping": True}
        assert occupant_load._vestibule_clash(room_) == "it is a sleeping room"
        assert occupant_load._vestibule_clash({**room_, "sleeping": False}) == ""
        assert occupant_load._may_seat({**room_, "sleeping": False}, FACTORS["functions"], vestibule=True) is False


# ---- the floor area measured whatever the routes (the Europa eval, 2026-12-02) ------------------------------------
# routes._floor_area measures a room's area though its story's routes stop; what the routes used to rule out is ruled
# out here: an enclosed area with no Room, whose occupants no room counts; whose egress passes through a room (1004.2);
# whether a room is itself an exit

def _restaurant(**fields):
    """A dining room (0-30 by 0-20, assembly unconcentrated, 15 net: 40 occupants) with a door out, a kitchen beside it
    (30.5-50.5 by 0-20, commercial kitchen, 200 gross: 2) and a stair room behind (0-10 by 20.5-30.5) whose function
    isn't stated. `fields`: {room id: {field: value or None to take it out}}."""
    rooms = [room("d", rect(0, 0, 30, 20), use="other", lockable=False, function="assembly_unconcentrated"),
             room("k", rect(30.5, 0, 50.5, 20), use="kitchen", lockable=False, function="commercial_kitchen"),
             room("s", rect(0, 20.5, 10, 30.5), use="other", lockable=False)]
    for r in rooms:
        for k, v in (fields.get(r["id"]) or {}).items():
            if v is None:
                r.pop(k, None)
            else:
                r[k] = v
    desc = description(rooms, [door("x", (-0.25, 5), (0, 1), ("d", "outside"), exit_id="A"),
                               door("dk", (30.25, 5), (0, 1), ("d", "k")), door("ds", (5, 20.25), (1, 0), ("d", "s"))])
    desc["story_outlines"] = [{"level": "L1", "outer": [list(p) for p in rect(-0.5, -0.5, 51, 31)],
                               "inner": [list(p) for p in rect(0, 0, 50.5, 30.5)]}]
    return desc


def _applied(desc, building=None):
    parts = measure(desc, ground={"flat": 0})["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False} if building is None else building)
    return parts


def test_the_routes_measured_a_room_has_its_load_as_before():
    """The dining room's own load is 40 (600 / 15 net); the kitchen and the stair room open only into it, so its
    1004.2 load carries theirs too (GOD-130, review round 1, finding 6: before, 40 alone): at the least 40 + 400 / 200
    + 100 / 150 = 42.667, by hand, once the building rules out a mezzanine and occupied outdoor areas."""
    parts = _applied(_restaurant(s={"function": "business"}), {"occupant_load_increased": False, "mezzanines": False,
                                                                "occupied_outdoor_areas": False})
    d = _space(parts, "d")
    low, high = [r["value"] for r in d["readings"]["space_occupant_load"]]
    assert low == pytest.approx(40 + 400 / 200 + 100 / 150) and high >= low
    assert occupant_load.OWN_LOAD not in d["more"]


def test_routes_not_measured_a_room_says_its_own_load_and_the_story_adds_it():
    # the dining room something stands in (Revit leaves its `floor` out, sends its area outline): the story's routes
    # stop, every room's area is still measured; whose egress passes through a room isn't known (a closet served
    # through it, 1004.2), so no room's own load is given as the space's, but the story's is their sum
    desc = _restaurant(d={"floor": None, "area_outline": [list(p) for p in rect(0, 0, 30, 20)]},
                       s={"function": "business"})
    parts = _applied(desc)
    d, k, s = (_space(parts, r) for r in "dks")
    for p in (d, k, s):
        assert "space_occupant_load" not in p["measures"] and not (p.get("readings") or {}).get("space_occupant_load")
        assert p["not_measured"]["space_occupant_load"].startswith("its own occupant load is "), p["not_measured"]
        assert "isn't known, so its load as a space isn't worked out: the story's routes aren't measured" in \
            p["not_measured"]["space_occupant_load"]
    assert d["more"][occupant_load.OWN_LOAD] == {"area_sf": 600.0, "factor": 15, "area_basis": "net", "lower": 40.0,
                                                 "upper": 40.0}
    assert "its own occupant load is 40.0 (600.0 sq ft / 15 net, Table 1004.5)" in d["not_measured"]["space_occupant_load"]
    # the kitchen's gross share: 50.5 x 30.5 inside the walls, less the net dining room, over the gross rooms
    (story,) = parts["story"]
    gross_rooms = 400.0 + 100.0
    # the law's count (GOD-140): every room's own area / its factor, and the area outside them (corridor, walls) at the
    # densest gross factor on the story, business's 150 (research note 2026-12-21 §1c)
    rest = 50.5 * 30.5 - 600.0 - gross_rooms
    assert _values(story, "story_occupant_load") == pytest.approx([40.0 + 400 / 200 + 100 / 150 + rest / 150])


def test_an_enclosed_area_with_no_room_leaves_the_story_load_and_its_ceiling_open():
    # the areas measured though the routes stop: an enclosed area with no Room on the story (a `maybe` space of no
    # area, routes._maybe_parts) still leaves the story's load, and its floor-area ceiling, open: its occupants no
    # room counts
    desc = _restaurant(s={"function": "business"})
    desc["unknown_spaces"] = [{"id": "u", "name": "An enclosed area on Level 1 has no Room (62.5 sq ft)", "level": "L1"}]
    facts = {"occupant_load_increased": False, "loads_not_by_area": False, "occupied_outdoor_areas": False,
             "mezzanines": False}
    parts = _applied(desc, facts)
    (story,) = parts["story"]
    assert _space(parts, "d")["more"][occupant_load.OWN_LOAD]["lower"] == 40.0       # the rooms' areas measured
    assert "story_occupant_load" not in story["measures"] and not story.get("readings", {}).get("story_occupant_load")
    assert "An enclosed area on Level 1 has no Room (62.5 sq ft)" in story["not_measured"]["story_occupant_load"]
    assert "story_occupant_load" not in (story.get("bounds") or {})          # nor its floor-area ceiling
    assert not any("space_occupant_load" in (p.get("bounds") or {}) for p in parts["space"])
    # the same story with the area drawn as a room is bounded (the ceiling is withheld for the enclosed area alone)
    parts = _applied(_restaurant(s={"function": None}), facts)
    assert "story_occupant_load" in parts["story"][0]["bounds"]


def test_a_room_with_no_function_whose_routes_arent_measured_may_be_an_exit():
    # the stair room states no function: with the routes measured it is a space (no door marks it an exit) and its
    # function is asked; with them not measured, whether it is an exit isn't known, which no function settles alone
    asked = _space(_applied(_restaurant()), "s")["not_measured"]["space_occupant_load"]
    assert asked == occupant_load.NOT_GIVEN
    parts = _applied(_restaurant(d={"floor": None, "area_outline": [list(p) for p in rect(0, 0, 30, 20)]}))
    s = _space(parts, "s")
    assert s["not_measured"]["space_occupant_load"].startswith(occupant_load.EXIT_UNKNOWN.split("{")[0])
    (story,) = parts["story"]
    assert "story_occupant_load" not in story["measures"]
    assert occupant_load.FUNCTIONS_ONLY not in (story.get("more") or {}).get("story_occupant_load", {})


def test_a_story_whose_gross_share_isnt_known_says_its_lower_reading():
    desc = _restaurant(s={"function": "business"})
    desc["story_outlines"] = []
    (story,) = _applied(desc)["story"]
    assert story["not_measured"]["story_occupant_load"] == occupant_load.GROSS_NOT_MEASURED + \
        occupant_load.LOWER_ONLY.format(whose="its rooms' own areas alone give", low="42.666667")   # the lower reading, exact
    assert "story_occupant_load" not in story["measures"]


def test_a_load_said_in_words_is_rounded_the_cautious_way():
    """Merge train 9's cold review: the loads train 8 says in a reason were written to the nearest tenth, so a room's
    own load of 49.04 read "49.0" on a needs-review row of Table 1006.2.1's 49-occupant line. A load, or the upper of
    two readings, rounds up; the lower of two readings is written exactly (skeptic A: rounded down, 49.04 would still
    read "49.0"); never to the nearest."""
    p = {"not_measured": {}}
    occupant_load._own_only(p, 735.6, {"factor": 15, "area": "net"}, 49.04, 49.04, "x", "why")
    said = p["not_measured"]["space_occupant_load"]
    assert said.startswith("its own occupant load is 49.1 (735.6 sq ft / 15 net"), said
    p = {"not_measured": {}}
    occupant_load._own_only(p, 735.61, {"factor": 15, "area": "net"}, 49.04, 104.06, "x", "why")
    # (a net room: never grossed up, review round 5 of #677)
    assert "49.04 from its own area, up to 104.1 at one occupant per 7 sq ft" in p["not_measured"]["space_occupant_load"]
    assert "(735.7 sq ft" in p["not_measured"]["space_occupant_load"]
    part = {"not_measured": {}, "measures": {}}
    occupant_load._give(part, "space_occupant_load", 23.06, 49.01, "x")
    assert part["not_measured"]["space_occupant_load"].startswith("given as two readings (23.06 from the room's own "
                                                                  "area, Gordium's reading, to confirm; 49.1 grossed "
                                                                  "up"), part["not_measured"]
    assert occupant_load._tenth(40.0, "up") == "40.0" and occupant_load._tenth(39.99999999, "up") == "40.0"
    assert occupant_load._tenth(343.0000028 / 7, "up") == "49.0"      # equal to 49 to the checker (round 3)
    # beside the greatest story load's whole persons (ceil with no such margin: 50), never "49.0" (round 4)
    for v in (343.0000028 / 7, 49.00000005):
        assert occupant_load._story_most({"measures": {"story_occupant_load": v}})[1].startswith("49.1 "), v
    assert occupant_load._story_most({"measures": {"story_occupant_load": 49.0}})[1].startswith("49.0 ")
    assert occupant_load._tenth(500.04, "down") == "500.04" and occupant_load._tenth(1234.51, "up", True) == "1,234.6"


# ---- GOD-19: a door another story's occupants may pass (1004.2.3, 1005.3.1, 1005.6, 1028.2) -----------------------

def _stories_with_loads(l2_fn="classroom", level3=False):
    """model_measurement's test_routes_doors._two_stories (a stair enclosure from Level 1 to Level 2, its own door
    outside on Level 1), each story's room k a classroom (400 sq ft net / 20 = 20 occupants); Level 3, listed with no
    rooms, where asked (a flight reaching it: its load isn't known)."""
    import test_routes_doors as doors
    desc = doors._two_stories()
    for r in desc["rooms"]:
        if r["id"] == "kL1" or (r["id"] == "kL2" and l2_fn):
            r["function"] = l2_fn if r["id"] == "kL2" else "classroom"
    if level3:
        desc["levels"].append({"id": "L3", "name": "Level 3", "elevation": 20})
        desc["stairs"].append({"id": "st2", "nosings": [[[31, -10 + 0.5 * n, 10 + 0.625 * (n + 1)],
                                                          [34, -10 + 0.5 * n, 10 + 0.625 * (n + 1)]]
                                                         for n in range(16)]})
    return desc


def test_the_stairs_door_out_carries_the_story_above_at_its_most_and_none_of_it_at_its_least():
    """By hand: the stair's door outside on Level 1 serves no Level 1 room for sure (the stair is entered from the
    corridor; Level 1's room may leave by the west door), so its least is 0; its most is Level 1's 20, whose way out
    may run corridor, stair, out (the live eval of #520: it read none of them, a false pass at 50), plus Level 2's
    whole load, 20, the only story above (1005.3.1: each story's considered individually): 40. The west door and the
    room doors, on no path from the stair, keep their own story's load (20, 20, 20)."""
    got = _door_loads(_stories_with_loads())
    out = got["out"]
    # live eval of #520: Level 1's own room may go corridor -> the stair -> out, so its 20 count too: 20 + 20 = 40
    assert _values(out, "moe_door_occupant_load") == pytest.approx([0, 40])
    assert out["not_measured"]["moe_door_occupant_load"].startswith("given as two readings (0, the rooms of its own")
    assert "Level 2" in out["not_measured"]["moe_door_occupant_load"]
    assert out["more"]["egress_through"]["other_levels"]["loads"] == pytest.approx(
        {"own_least": 0, "own_most": 20, "above_most": 20, "below_most": 0, "one_way": True, "beside_most": 0})
    assert _values(got["dL1"], "moe_door_occupant_load") == pytest.approx([20])
    assert _values(got["dL2"], "moe_door_occupant_load") == pytest.approx([20])
    assert _values(got["w"], "moe_door_occupant_load") == pytest.approx([0, 20])
    assert "other_levels" not in got["w"]["more"]["egress_through"]


def test_another_storys_load_not_worked_out_leaves_the_door_unmeasured_never_its_own_storys_alone():
    """Level 2's room with no function: its story's load isn't known, so the stair's door out on Level 1 isn't worked
    out (never 0, Level 1's alone), and says which level; a level the flights reach with no rooms the same."""
    out = _door_loads(_stories_with_loads(l2_fn=None))["out"]
    assert not _values(out, "moe_door_occupant_load")
    why = out["not_measured"]["moe_door_occupant_load"]
    assert why.startswith("another story's occupants may pass through the door") and "Level 2" in why, why
    out = _door_loads(_stories_with_loads(level3=True))["out"]
    assert not _values(out, "moe_door_occupant_load")
    assert "the occupant load of Level 3, whose occupants may come, isn't worked out" in \
        out["not_measured"]["moe_door_occupant_load"]


def test_stories_above_and_below_converging_add_and_stories_above_take_the_largest():
    """_other_stories by hand: a door's own 5 to 10, stories above of 20 and 30 (by one way, the largest, 30: not
    added, 1004.2.3, 1005.3.1) and one below of 12 (converging, 1005.6): 5 and 10 + 30 + 12 = 52. By two ways (two
    stairs' rooms), each story may come by its own: 10 + 20 + 30 + 12 = 72 (1028.3, review round 1, finding 5);
    two levels near enough to be one story are one group, their loads added: 10 + 50 + 12 = 72 by one way (finding 4).
    The building not saying its outdoor areas are unoccupied: not worked out (1004.7, finding 1)."""
    stories = {"A": {"measures": {"story_occupant_load": 20}}, "B": {"readings": {"story_occupant_load": [
        {"value": 25}, {"value": 30}]}, "measures": {}}, "C": {"measures": {"story_occupant_load": 12}}}

    def door(above, rooms=("s",)):
        return {"id": "x", "name": "x", "measures": {}, "not_measured": {}, "more": {"egress_through": {
            "other_levels": {"above": above, "below": [["C"]], "rooms": list(rooms), "unplaced": [],
                             "one_way": len(rooms) == 1}}}}
    for above, rooms, want in (([["A"], ["B"]], ("s",), 52), ([["A"], ["B"]], ("s", "t"), 72), ([["A", "B"]], ("s",), 72)):
        d = door(above, rooms)
        occupant_load._other_stories([(d, 5.0, 10.0)], stories, {}, {"occupied_outdoor_areas": False})
        assert _values(d, "moe_door_occupant_load") == pytest.approx([5, want]), (above, rooms)
    d = door([["A"]])
    occupant_load._other_stories([(d, 5.0, 10.0)], stories, {}, {})
    assert not _values(d, "moe_door_occupant_load")
    assert occupant_load.DOOR_OTHER_OUTDOOR in d["not_measured"]["moe_door_occupant_load"]


def test_1010_1_2_1_reads_the_stair_doors_most_with_the_story_above():
    """The stair's door out swinging in (against egress): at Level 2's 20 occupants the most is under 50, so it may
    (complies); Level 2's room 1,100 sq ft (55 occupants): the most is 55, the least 0, so the row needs review (never
    a pass on Level 1's rooms alone, never a fail on the most alone)."""
    from rule_format import parts as rule_parts
    from rule_format.place import place
    from rule_format.published import frozen
    from rule_format.rulebook import joined_rulebook
    ithaca = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    folder, book = next((f, b) for f, b in place(ithaca).inherited_rulebooks() if f.name == "new_york_state_building")
    published = frozen(folder, book)
    rule = next(r for r in joined_rulebook(book, published["book"])["rules"]
                if r["id"] == "general.bc_1010_1_2_1_direction_of_swing")
    allowed = {**ALLOWED, **published["kinds"]}
    for deep, want in ((20, ["pass", "pass"]), (55, ["pass", "fail"])):
        desc = _stories_with_loads()
        k = next(r for r in desc["rooms"] if r["id"] == "kL2")
        k["floor"] = [list(p) for p in rect(0, 6.5, 20, 6.5 + deep)]
        o = next(x for x in desc["doors"] if x["id"] == "out")
        o.update(swings_into="sL1", operation="side_hinged")
        out = _door_loads(desc)["out"]
        assert out["measures"]["moe_door_swings_with_egress"] is False
        got = [rule_parts.part_outcome(rule, {"occupancy_group": "B", "occupied_outdoor_areas": False, **out["measures"],
                                              "moe_door_occupant_load": float(v)}, allowed)
               for v in _values(out, "moe_door_occupant_load")]
        assert got == want, deep


def test_an_exit_stairs_own_room_where_it_discharges_holds_no_load_and_its_doors_carry_the_story_above():
    """The twelve-unit building's Stair 2: no door of its own outside on Level 1, its door into the corridor not marked
    an exit (it discharges through the corridor), so on Level 1 its room is no exit. It lies within Level 2's exit
    stair room and a flight stands in it: the same enclosure, used for nothing but egress (1023.1), so it holds no
    load of its own (never "set its function"), Level 1's load is worked out (20), and by hand: the stair's door carries
    the stair's people only, none for sure and at most Level 2's 20; the west door, Level 1's only way out, carries
    Level 1's 20 for sure and at most 20 plus Level 2's 20, 40."""
    desc = _stories_with_loads()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "out"]
    e = next(d for d in desc["doors"] if d["id"] == "eL1")
    for k in ("exit_id", "exit_kind"):
        e.pop(k, None)
    parts = measure(desc, ground={"flat": 0.0})["parts"]   # (GOD-135: the way in shown)
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    s1 = next(p for p in parts["space"] if p["id"] == "sL1")
    assert s1["not_measured"]["space_occupant_load"].startswith("it is the exit stair's own enclosure"), s1
    l1 = next(p for p in parts["story"] if p["id"] == "L1")
    assert _values(l1, "story_occupant_load") == pytest.approx([20])
    got = {d["id"]: d for d in parts["means_of_egress_door"]}
    assert _values(got["eL1"], "moe_door_occupant_load") == pytest.approx([0, 20])
    assert _values(got["w"], "moe_door_occupant_load") == pytest.approx([20, 40])


def test_the_live_evals_stair_door_fails_at_50_with_its_own_storys_people():
    """The live eval of #520, finding 1, by hand: Level 2's room 600 sq ft (30), the stair's door out swinging against
    egress: its most is Level 1's 20 plus Level 2's 30, 50, so 1010.1.2.1 can fail (needs review at 0 and 50, never
    the pass it read at 0 and 30)."""
    from rule_format import parts as rule_parts
    from rule_format.place import place
    from rule_format.published import frozen
    from rule_format.rulebook import joined_rulebook
    ithaca = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    folder, book = next((f, b) for f, b in place(ithaca).inherited_rulebooks() if f.name == "new_york_state_building")
    published = frozen(folder, book)
    rule = next(r for r in joined_rulebook(book, published["book"])["rules"]
                if r["id"] == "general.bc_1010_1_2_1_direction_of_swing")
    allowed = {**ALLOWED, **published["kinds"]}
    desc = _stories_with_loads()
    k = next(r for r in desc["rooms"] if r["id"] == "kL2")
    k["floor"] = [list(p) for p in rect(0, 6.5, 20, 36.5)]
    next(x for x in desc["doors"] if x["id"] == "out").update(swings_into="sL1", operation="side_hinged")
    out = _door_loads(desc)["out"]
    assert _values(out, "moe_door_occupant_load") == pytest.approx([0, 50])
    got = [rule_parts.part_outcome(rule, {"occupancy_group": "B", "occupied_outdoor_areas": False, **out["measures"],
                                          "moe_door_occupant_load": float(v)}, allowed)
           for v in _values(out, "moe_door_occupant_load")]
    assert got == ["pass", "fail"]


def test_a_split_level_beside_the_doors_own_is_always_added():
    """The live eval of #520, finding 2: levels at 0, 5 and 13.5 ft, one stairway: Lb (5 ft) may be one story with
    Level 1, so its people are Level 1's, added, never set against Level 2's (the largest of the stories above)."""
    d = {"id": "x", "name": "x", "measures": {}, "not_measured": {}, "more": {"egress_through": {"other_levels": {
        "above": [["L2"]], "below": [], "beside": ["Lb"], "rooms": ["s"], "unplaced": [], "one_way": True}}}}
    stories = {"L2": {"measures": {"story_occupant_load": 20}}, "Lb": {"measures": {"story_occupant_load": 20}}}
    occupant_load._other_stories([(d, 0.0, 20.0)], stories, {}, {"occupied_outdoor_areas": False})
    assert _values(d, "moe_door_occupant_load") == pytest.approx([0, 60])


def test_a_storys_load_counts_the_area_outside_its_rooms_at_the_densest_gross_factor():
    """Research note 2026-12-21 §1c (review round 1 of #591): a residential room (200 gross) and an accessory storage
    room (300 gross) share a story's corridors, stairs and walls; how the code splits them isn't said, so the story
    counts them at 200, the most people any split gives (the proportional split it replaced, each share at its own
    room's factor, gave 7.5 here against 7.85)."""
    parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("residential", "accessory_storage_mechanical"))
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    rest = 1800 - 690 - 690
    want = 690 / 200 + 690 / 300 + rest / 200
    assert _values(parts["story"][0], "story_occupant_load") == pytest.approx([want])
    proportional = 690 * (1800 / 1380) / 200 + 690 * (1800 / 1380) / 300
    assert want > proportional + 0.3                       # the old split's count, which a story could pass on


def test_a_storys_load_of_net_rooms_only_counts_no_corridor():
    """202 FLOOR AREA, NET leaves corridors, stairs and toilets out: a story of net-factor rooms only adds nothing for
    the area outside them (_story_law), one value with the increase ruled out."""
    parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("classroom", "classroom"))
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    f = FACTORS["functions"]["classroom"]
    assert f["area"] == "net"
    assert _values(parts["story"][0], "story_occupant_load") == pytest.approx([2 * 690 / f["factor"]])


def test_the_densest_gross_factor_holds_whether_or_not_the_increase_is_taken():
    """Review round 3 of #591: with 1004.5.1's increase not ruled out, the gross / 7 floor doesn't cover a story whose
    net room is denser than 7 (standing space, 5 net): a gaming floor (11 gross) and an apartment (200 gross) sharing
    1,000 sq ft outside every room beside 1,500 sq ft of standing space. The proportional split gave 385.7; the law's
    count, the area outside the rooms at 11, is 400.5, and the story is never counted below it."""
    parts, desc = _story(gross=2700.0, areas=(100.0, 100.0, 1500.0),
                         functions=("gaming_floor", "residential", "assembly_standing"))
    occupant_load.apply(parts, desc, FACTORS, None)
    want = 100 / 11 + 100 / 200 + 1500 / 5 + 1000 / 11
    got = _values(parts["story"][0], "story_occupant_load")
    assert min(got) == pytest.approx(want) and min(got) > 2700 / 7


def test_a_net_storys_increase_reading_never_says_its_gross_area_is_included():
    """GOD-140, review round 1: a story of net-factor rooms only counts their net areas (202 FLOOR AREA, NET leaves
    its corridors and stairs out), so its two readings (1004.5.1's increase not ruled out) say so, never "the story's
    whole gross area included"; a gross story's do."""
    for functions, words in ((("classroom", "classroom"), "corridors, stairs and toilets left out"),
                             (("residential", "residential"), "the story's whole gross area included")):
        parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=functions)
        occupant_load.apply(parts, desc, FACTORS, None)
        said = parts["story"][0]["not_measured"]["story_occupant_load"]
        assert words in said, (functions, said)
        assert ("whole gross area" in said) == (functions[0] == "residential"), said


def test_a_load_whose_readings_differ_by_the_increase_alone_is_named_by_it_never_as_gordiums_reading():
    """Review round 2 of #602: a room's or a story's two readings that differ only by 1004.5.1's increase are named by
    that fact (not stated: its own question, whose card asks it; stated taken: the design's own load, a person's),
    never as Gordium's reading of a room's own area, nor "not stated" of a fact the building states."""
    from rule_format import parts as part_rules
    for building, tag in ((None, occupant_load.INCREASE_QUESTION),
                          ({"occupant_load_increased": True}, occupant_load.INCREASE_TAKEN)):
        parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("classroom", "residential"))
        occupant_load.apply(parts, desc, FACTORS, building)
        for p in parts["space"] + parts["story"]:
            name = "story_occupant_load" if p in parts["story"] else "space_occupant_load"
            got = (p.get("readings") or {}).get(name)
            # the classroom's own area (net) is the law's count: the increase alone; the residential room's own area
            # is Gordium's reading (research note §1b), still said to confirm beside the increase (round 3 of #602)
            gross = p.get("name") == "Room 1"
            # the story (a classroom's net area beside a residential gross use) is class B, Gordium's reading to
            # confirm, never the law's count (review round 5 of #602; this assert pinned the gap before)
            story = p in parts["story"]
            want = {tag, occupant_load.QUESTION} if gross else {tag, occupant_load.STORY_COUNT} if story else {tag}
            assert got and {t for r in got for t in r["named"]} == want, (building, p["id"], got)
            said = p["not_measured"][name]
            assert ("states it takes" in said) == (tag == occupant_load.INCREASE_TAKEN), said
            answers = [r["named"] for r in got]
            words = part_rules.reading_words(answers, answers[:1], answers[1:])
            assert ("Gordium's reading, to confirm" in words) == (gross or story) and                 part_rules.is_reading_words(words), words
            assert "as Table 1004.5 counts them" not in words or not gross or "the room's own area" in words, words
            assert ("isn't stated" in words) == (building is None), words
            if gross:   # every answer pair one value: the own area, the gross-up, and the increase under either
                own, up = 690 / 200, (1800 - 690) / 200   # the classroom is net: the rest is its share
                most = 1800 / 7 - 690 / 20          # averaging, open (review round 2 of #677): less the classroom
                assert sorted(r["value"] for r in got) == pytest.approx(sorted([own, up, most, most]))
    # with the increase ruled out, a gross room's own area against its gross-up is Gordium's reading, to confirm
    parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("residential", "residential"))
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    got = parts["space"][0]["readings"]["space_occupant_load"]
    assert {t for r in got for t in r["named"]} == {occupant_load.QUESTION}


def test_a_story_with_net_rooms_beside_a_gross_use_is_gordiums_reading_to_confirm_never_the_laws_count():
    """Review round 5 of #602: a story whose net-factor rooms sit beside a gross use (research note §1a, class B) is
    Gordium's conservative reading, said to confirm with its source beside its rows, one value (the increase ruled
    out) or two (not stated, or stated taken), never "as Table 1004.5 counts it"; its value is kept, and a pass on it
    stays a pass (never fewer people than the law's). A story of one gross use alone is the law's count, plain."""
    from rule_format import parts as part_rules
    for building in ({"occupant_load_increased": False}, None, {"occupant_load_increased": True}):
        parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("classroom", "residential"))
        occupant_load.apply(parts, desc, FACTORS, building)
        story = parts["story"][0]
        assert part_rules.TO_CONFIRM in story["rests_on"]["story_occupant_load"], story
        assert "floor_area_readings.md" in story["rests_on"]["story_occupant_load"]
        law = 690 / 20 + (1800 - 1380) / 200 + 690 / 200          # the classroom net, the rest at the gross factor
        if building == {"occupant_load_increased": False}:
            assert story["measures"]["story_occupant_load"] == pytest.approx(law)
            row = part_rules.rows({"id": "r", "for_each": "story", "check": "story_occupant_load <= 1000",
                                   "when_none": "needs_review", "kind": "check"},
                                  {"story": [story]}, {}, Context.for_jurisdiction(NY).allowed())[0]
            assert row["outcome"] == "pass" and part_rules.TO_CONFIRM in " ".join(row["rests_on"]), row
        else:
            said = story["not_measured"]["story_occupant_load"]
            assert "as Gordium counts it (its reading, to confirm" in said and "as Table 1004.5 counts it" not in said
            assert sorted(r["value"] for r in story["readings"]["story_occupant_load"])[0] == pytest.approx(law)
    for building in ({"occupant_load_increased": False}, None):   # one gross use alone: the law's count, plain
        parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("residential", "residential"))
        occupant_load.apply(parts, desc, FACTORS, building)
        story = parts["story"][0]
        # (GOD-201: with the increase not ruled out, its most is the whole floor at 7, Gordium's upper bound, said to
        # confirm: that reading alone, never the count's)
        said_on = (story.get("rests_on") or {}).get("story_occupant_load")
        assert said_on == (None if building else part_rules.question_words([occupant_load.FLOOR_AT_SEVEN])), story
        assert all(occupant_load.STORY_COUNT not in r["named"]
                   for r in (story.get("readings") or {}).get("story_occupant_load") or [])
        said = (story.get("not_measured") or {}).get("story_occupant_load") or ""
        assert "to confirm" not in said


def _story_row(story, check):
    from rule_format import parts as part_rules
    return part_rules.rows({"id": "r", "for_each": "story", "check": check, "when_none": "needs_review",
                            "kind": "check"}, {"story": [story]}, {}, Context.for_jurisdiction(NY).allowed())[0]


def test_a_class_b_storys_two_readings_alike_still_say_its_reading_to_confirm():
    """Review round 6 of #602: a class B story's two readings (the increase not stated, or stated taken) that both
    fail, or both pass, gave a plain row: rests_on read only measures with one value. Each row says the reading."""
    from rule_format import parts as part_rules
    for building in (None, {"occupant_load_increased": True}):
        parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("classroom", "residential"))
        occupant_load.apply(parts, desc, FACTORS, building)
        story = parts["story"][0]
        assert "story_occupant_load" in story["readings"] and "story_occupant_load" not in story["measures"]
        for check, want in (("story_occupant_load <= 10", "fail"), ("story_occupant_load <= 1000", "pass")):
            row = _story_row(story, check)
            assert row["outcome"] == want and part_rules.TO_CONFIRM in " ".join(row.get("rests_on") or []), row


def test_a_story_of_two_gross_uses_at_different_factors_is_gordiums_reading_to_confirm():
    """Review round 6 of #602: two gross factors with no net rooms (research note §1c: how they share the corridors
    isn't said; the denser takes it) is Gordium's reading, to confirm, with §1c as its source, never class A; one gross
    factor twice stays the law's count, plain."""
    from rule_format import parts as part_rules
    for building in ({"occupant_load_increased": False}, None):
        parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("business", "residential"))
        occupant_load.apply(parts, desc, FACTORS, building)
        story = parts["story"][0]
        said = story["rests_on"]["story_occupant_load"]
        assert part_rules.TO_CONFIRM in said and "§1c" in said and "§1a" not in said, said
        law = 690 / 150 + 690 / 200 + (1800 - 1380) / 150            # the area outside the rooms at the denser
        got = story["measures"].get("story_occupant_load") or min(
            r["value"] for r in story["readings"]["story_occupant_load"])
        assert got == pytest.approx(law)
        assert part_rules.TO_CONFIRM in " ".join(_story_row(story, "story_occupant_load <= 1000")["rests_on"])
    parts, desc = _story(gross=1800.0, areas=(690.0, 690.0), functions=("business", "business"))
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    assert "story_occupant_load" not in (parts["story"][0].get("rests_on") or {})


# every note the routes put among a door's other levels, read from the routes module itself (never from
# occupant_load.ROUTES_NOTES, which this pins: a note left out of it would lose its case, #643's review round 3)
ROUTES_OWN_NOTES = [v for k, v in sorted(vars(routes_module).items())
                    if (k == "UNLISTED_LEVEL" or k.startswith(("WAY_IN_", "STORIES_"))) and isinstance(v, str)]


def test_every_routes_note_is_one_of_occupant_loads_routes_notes():
    assert len(ROUTES_OWN_NOTES) >= 7 and set(ROUTES_OWN_NOTES) == set(occupant_load.ROUTES_NOTES)


@pytest.mark.parametrize("levels, roof", [([note], False) for note in ROUTES_OWN_NOTES]
                         + [(["L3"], True), (["L3", routes_module.UNLISTED_LEVEL], True)])
def test_a_doors_other_levels_ask_for_not_a_story_only_where_a_real_level_is_open(levels, roof):
    """GOD-135 (round 4 of #643's review): a door whose other levels not worked out are only the routes' own notes (a
    level not listed, a way in not proven) is never told Gordium: Not a story settles it; with a real level among
    them (Level 3, its rooms not read), it is."""
    d = {"not_measured": {"moe_door_occupant_load": "x"},
         "more": {"egress_through": {"other_levels": {"above": [levels], "below": [], "beside": []}}}}
    occupant_load._other_stories([(d, 1.0, 2.0)], {}, {"L3": "Level 3"}, {})
    said = d["not_measured"]["moe_door_occupant_load"]
    assert (occupant_load.DOOR_OTHER_ROOF in said) is roof, said


def test_a_room_others_pass_through_carries_their_loads_once_no_other_story_can_come(  # GOD-130
        ):
    """1004.2's cumulative load, summed (GOD-130): with the stairs, ramps and ladders listed as none (no other story's
    occupants can arrive), the kitchen (100 sq ft, classroom, 20 net: 5) carries the closet served through it (12 sq
    ft, exhibit gallery, 30 net: 0.4): 5.4, one value (both net factors, so its two bounds agree). With a stair that
    may stand anywhere and another level listed, the same: another story's occupants are never added to a room's own
    load (1004.2.3; the orchestrator, 2026-12-21, withdrawing review round 3's strict reading)."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    parts = measure(desc)["parts"]
    assert _space(parts, "k")["more"]["passed_by"] == {"may": ["cl"], "must": ["cl"], "outside": []}
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(5 + 12 / 30)
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})     # another level a stair may come from
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(5 + 12 / 30)


def test_a_room_others_pass_through_waits_on_the_mezzanine_fact_as_a_door_does():
    """The sum is a door's (occupant_load._door_bounds): a mezzanine not ruled out may add its occupants (1004.2.2),
    so it isn't worked out, the reason in the room's words."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    got = _space(parts, "k")["not_measured"]["space_occupant_load"]
    assert got.startswith("other rooms' egress passes through it (1004.2") and "the room's occupant load isn't" in got
    assert "door" not in got.split("(1004.2.2)")[0].replace("mezzanine", "")


def test_a_room_others_walk_through_unmarked_carries_their_loads_too():
    """Review round 1, finding 6 (on main before GOD-130, confirmed by two skeptics): a kitchen not marked Pass through,
    with a closet of its own load opening only into it, gave its own load alone (5), below 1004.2's cumulative load:
    now it carries the closet's too (5 + 12 / 30 = 5.4), as a marked one does."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    k = next(r for r in desc["rooms"] if r["id"] == "k")
    k["pass_through"] = False
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(5 + 12 / 30)


def test_a_room_passed_through_by_one_with_no_function_asks_that_function_once():
    """Review round 1, finding 5: the sum waits on a room's function: the reason asks for that function, once, at
    its end, never also for the load by hand."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    cl = next(r for r in desc["rooms"] if r["id"] == "cl")
    cl.update(use="other", function=None)
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    got = _space(parts, "k")["not_measured"]["space_occupant_load"]
    assert got.endswith(occupant_load.STORY_FUNCTION) and occupant_load.LOAD_STATED not in got


def test_another_storys_people_are_never_added_to_a_rooms_own_load():
    """1004.2.3: "Other than for the egress components designed for convergence in accordance with Section 1005.6, the
    occupant load from separate stories shall not be added" (1005.6 sizes the converging components' capacity, the
    doors' loads, never a room's own occupant load). The kitchen, not marked Pass through, its closet's egress through
    it, on a story of two levels where a stair may stand anywhere: 5 + 0.4 = 5.4, this story's rooms alone (review
    round 3's strict reading withdrawn by the orchestrator, 2026-12-21)."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    k = next(r for r in desc["rooms"] if r["id"] == "k")
    k["pass_through"] = False
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(5 + 12 / 30)


def test_who_passes_not_known_holds_a_room_others_may_pass_never_one_of_one_door():
    """Review round 4 (to be confirmed by two skeptics): where the routes can't say who passes through a room (a door
    marked an exit enclosure whose exit names neither room it joins), a room with more than one door may be passed
    through, so its own load alone isn't given, saying why; a room of one door is passed through by no one, its own
    load stands."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    kc = next(d for d in desc["doors"] if d["id"] == "kc")
    kc.update(exit_kind="exit_enclosure", exit_id="stair9")
    parts = measure(desc)["parts"]
    k, cl = _space(parts, "k"), _space(parts, "cl")
    assert "passed_by_why" in k["more"] and cl["more"]["passed_by"] == {"may": [], "must": [], "outside": []}
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    k, cl = _space(parts, "k"), _space(parts, "cl")
    assert "space_occupant_load" not in k["measures"] and not (k.get("readings") or {}).get("space_occupant_load")
    assert k["not_measured"]["space_occupant_load"]          # said why (the routes' own words, or the sum's)

def test_a_one_level_model_says_no_other_story():
    """Review round 2, wording (confirmed by two skeptics): one level listed, no stairs list: no other story can send
    anyone, so no "another story's occupants" words, as the doors read it; the kitchen's load is summed."""
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    k = next(r for r in desc["rooms"] if r["id"] == "k")
    k["pass_through"] = False
    parts = measure(desc)["parts"]
    assert _space(parts, "k")["more"]["passed_by"] == {"may": ["cl"], "must": ["cl"], "outside": []}
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(5 + 12 / 30)


def test_a_rooms_own_figure_is_dropped_where_who_passes_isnt_known():
    """Review round 4: _passed_loads itself: a room with its own load given, whose routes can't say who passes through
    it (`passed_by_why`, more than one way through), gives it no more: not worked out, saying why."""
    p = {"id": "k", "name": "k", "measures": {"space_occupant_load": 5.0}, "not_measured": {},
         "more": {"passed_by_why": "the room c is beside the exit door kc, whose exit ('stair9') is neither room"}}
    occupant_load._passed_loads([p], {"k": (5.0, 5.0)}, {"k": "k"}, "no share", {}, {}, {})
    assert "space_occupant_load" not in p["measures"]
    assert p["not_measured"]["space_occupant_load"] == occupant_load.PASSED_OPEN.format(
        why=p["more"]["passed_by_why"]) + ": " + occupant_load.LOAD_STATED


def test_a_room_marked_pass_through_on_a_story_not_all_read_is_never_its_own_load_alone():
    """Review round 5 (confirmed by two skeptics): k marked Pass through, one door read; b opens only into k by a
    passage drawn off the rooms' outlines (not read: the story's routes aren't measured). The unread passage may be
    the way others pass: k's own load (5) alone was given; now it isn't worked out."""
    desc = description([CORRIDOR, room("k", rect(10, 6.5, 20, 16.5), use="other", lockable=False, pass_through=True,
                                       function="classroom"),
                        room("b", rect(10, 17, 20, 27), use="other", lockable=False, function="classroom")],
                       [EXIT, door("kc", (15, 6.25), (1, 0), ("k", "c"))],
                       passages=[(("k", "b"), [(30, 40), (31, 40)])])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    k = _space(parts, "k")
    assert "space_occupant_load" not in k["measures"] and not (k.get("readings") or {}).get("space_occupant_load")
    assert k["not_measured"]["space_occupant_load"]


def test_a_room_an_outdoor_areas_people_may_come_in_through_is_held_as_its_door_is():
    """Review round 6 (two skeptics): a classroom with a patio door of its own (not an exit) and only the corridor
    beyond: an occupied outdoor area's people may come in through it (1004.7), so where the building doesn't rule
    them out its own load alone isn't given (the doors on the route are held the same way); ruled out, it is."""
    desc = description([CORRIDOR, room("k", rect(10, 6.5, 20, 16.5), use="other", lockable=False,
                                       function="classroom")],
                       [EXIT, door("kc", (15, 6.25), (1, 0), ("k", "c")),
                        door("pat", (20.25, 11), (0, 1), ("k", "outside"))])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    parts = measure(desc)["parts"]
    assert "k" in _space(parts, "k")["more"]["passed_by"]["outside"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False})
    k = _space(parts, "k")
    assert "space_occupant_load" not in k["measures"] and not (k.get("readings") or {}).get("space_occupant_load")
    assert "1004.7" in k["not_measured"]["space_occupant_load"]
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(5)


def test_a_summed_figure_is_never_given_where_the_storys_routes_arent_measured():
    """Round 6 (a backstop pinned on its own): an empty passer list on a story whose routes aren't measured gives no
    summed figure; the room's words and the routes' reason stand, said once."""
    from model_measurement.routes import ROUTES_NOT_MEASURED
    why = "the story's routes aren't measured: x"
    p = {"id": "k", "name": "k", "measures": {}, "not_measured": {"space_occupant_load": "its own load: " + why},
         "more": {"passed_by": {"may": [], "must": [], "outside": []}, ROUTES_NOT_MEASURED: why}}
    occupant_load._passed_loads([p], {"k": (5.0, 5.0)}, {"k": "k"}, "no share", {}, {}, {})
    assert "space_occupant_load" not in p["measures"]
    assert p["not_measured"]["space_occupant_load"] == "its own load: " + why


def test_a_lone_room_with_a_patio_door_says_the_outdoor_area_never_others_passing():
    """Review round 7: one classroom, its exit door and a patio door, nobody passing through: held for the outdoor
    area's people (1004.7) in the door's own words, never "other rooms' egress passes through it"; outdoor areas
    stated unoccupied, it is no room others pass through and its own load stands as before."""
    desc = description([room("k", rect(0, 0, 20, 10), use="other", lockable=False, function="classroom",
                             name="Classroom 101")],
                       [door("x", (-0.25, 5), (0, 1), ("k", "outside"), exit_id="A"),
                        door("pat", (20.25, 5), (0, 1), ("k", "outside"))])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False})
    said = _space(parts, "k")["not_measured"]["space_occupant_load"]
    assert "1004.7" in said and "other rooms' egress passes through it" not in said
    assert "Classroom 101" in said                                    # (a room's name keeps its capital letter)
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False, "mezzanines": False,
                                               "occupied_outdoor_areas": False})
    assert _space(parts, "k")["measures"]["space_occupant_load"] == pytest.approx(200 / 20)


def test_who_passes_differs_only_by_rooms_that_bring_someone_exit_rooms_left_out():
    """Review rounds 3 and 4 of #598: the room's own load beside 1004.2's sum says whether those who may pass differ
    from those who must (the sheets then say the two readings are who passes, not 1004.5.1's increase). A stair S
    discharging through the room (in the routes' `may`, never their `must`; an exit, so never in the sum) and a closet
    of no load that may pass are no difference; a loaded room that may but needn't pass is."""
    from design_checker.occupant_load import MEZZANINES, OUTDOOR, PASSED_OWN, _passed_loads

    def who(may, must, own):
        p = {"id": "k", "measures": {}, "not_measured": {}, "more": {"passed_by": {"may": may, "must": must}}}
        _passed_loads([p], {"k": (5.0, 14.3), **own}, {}, "no share", {MEZZANINES: False, OUTDOOR: False}, {}, None,
                      exit_ids=frozenset({"S"}))
        return p["more"][PASSED_OWN]["who"]
    d = {"d": (5.0, 14.3)}
    assert who(["S", "d"], ["d"], d) is False                       # the stair: an exit room, not who differs
    assert who(["cl", "d"], ["d"], {**d, "cl": (0.0, 0.0)}) is False   # the closet adds no one
    assert who(["d", "m"], ["d"], {**d, "m": (2.0, 3.0)}) is True    # m may pass, bringing 2 to 3: who differs


def test_a_passed_rooms_higher_reading_names_1004_5_1_where_the_increase_isnt_ruled_out():
    """Review round 5 of #598: a classroom marked passed through (200 sq ft, 20 net: 10), nobody else passing, and
    1004.5.1's increased load not ruled out: the higher reading, 200 / 7 = 28.6, is the increase, and the room has no
    gross factor. Its reason says so, never only "the story's area outside every room its gross factor counts"."""
    desc = description([room("k", rect(0, 0, 20, 10), use="other", lockable=False, function="classroom",
                             name="Classroom 101", pass_through=True)],
                       [door("x", (-0.25, 5), (0, 1), ("k", "outside"), exit_id="A")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    # its outline drawn round the room (GOD-201: a passed room's most at 7 takes the floor outside every room too,
    # here none; with no outline that floor isn't known, so its most isn't worked out)
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [20.5, -0.5], [20.5, 10.5], [-0.5, 10.5]],
                               "inner": [[0, 0], [20, 0], [20, 10], [0, 10]]}]
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"mezzanines": False, "occupied_outdoor_areas": False})
    k = _space(parts, "k")
    assert _values(k, "space_occupant_load") == pytest.approx([10, 200 / 7])
    said = k["not_measured"]["space_occupant_load"]
    assert said.startswith("given as two readings (10, its own at its least; 28.6, at its most: where 1004.5.1's "
                           "increase isn't ruled out, at one occupant per 7 sq ft (or its own factor where denser) "
                           "with the story's area outside every room at 7, or, where higher, the story's whole floor at 7 less the other rooms at their "
                           "Table 1004.5 loads; where it is ruled out, at its own factor with, where its gross factor "
                           "counts it, the story's area outside every room)"), said   # every cause, never "up to"


@pytest.mark.parametrize("words", [occupant_load.NO_LOAD.format(use="toilet"), occupant_load.VESTIBULE_LOAD],
                         ids=["toilet", "vestibule"])
def test_a_room_of_no_load_on_a_story_whose_routes_arent_measured_says_who_passes_isnt_known_once_and_plainly(words):
    """Round 3 review of #598 (two skeptics): a toilet with no function (none of its own) on a story whose routes aren't
    measured. Others may pass through it (1004.2), and who isn't known: its words say so plainly, never "(the sum: "
    with the routes' whole reason, which the story's line already gives; said once. The permit sheet then prints its
    own load only, 0, NEEDS REVIEW (never a plain 0 while the check says the sum isn't worked out). Round 4: a
    vestibule (none of its own, its own words) the same."""
    from model_measurement.routes import ROUTES_NOT_MEASURED
    from permit_sheets import building
    why = "the story's routes aren't measured: the room Commercial Kitchen (7) isn't read, (a long list)"
    p = {"id": "t", "name": "Men", "measures": {}, "not_measured": {"space_occupant_load": words},
         "more": {"passed_by_why": why, ROUTES_NOT_MEASURED: why}}
    for _ in range(2):                                     # twice: said once
        occupant_load._passed_loads([p], {"t": (0.0, 0.0)}, {"t": "Men"}, "no share", {}, {}, {})
    said = p["not_measured"]["space_occupant_load"]
    assert said == words + " (" + occupant_load.PASSED_UNKNOWN + "the story's routes aren't measured)", said
    assert "(the sum: " not in said and "Commercial Kitchen" not in said
    row = building.room_load(p)
    assert (row["load"], row["status"], row["note"]) == (0, building.NR, building.OWN_ONLY)
    assert building.load_words(row) == "0 own: NEEDS REVIEW"


def test_a_room_others_pass_through_on_a_story_with_a_room_outside_its_outline_gets_no_sum():
    """Chain D (GOD-172 beside main's GOD-130): kb, business, opens only into k1, so k1 carries kb's load (1004.2), its
    most with the area outside every room at the gross factor. With k2 outside the story's inner outline that area
    reads too small, so k1's sum is never given (a value or readings): its words say k2 lies outside. With the
    outline holding every room, the sum is given as its two readings."""
    for top, given in ((110.0, False), (125.0, True)):
        desc = _outline_layout(top)
        desc["rooms"].append(room("kb", rect(0, 96, 30, 105), use="other", lockable=False, function="business"))
        desc["doors"].append(door("db", (15, 95.75), (1, 0), ("kb", "k1")))
        parts = measure(desc)["parts"]
        occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
        k1 = _space(parts, "k1")
        assert k1["more"]["passed_by"]["must"] == ["kb"], k1["more"]
        assert bool(_values(k1, "space_occupant_load")) is given, (top, k1)
        if not given:
            assert "a room or enclosed space (k2) lies partly or wholly outside the story's inner outline" in \
                k1["not_measured"]["space_occupant_load"], k1["not_measured"]


# --- GOD-194: rooms whose outlines overlap ------------------------------------------------------------------------

def _overlap_layout(width: float, fa="business", fb="airport_waiting", top: float = 70.0):
    """A story 100 by `top` ft (inside its walls) with room A drawn 0 to 50 + `width` ft and room B 50 to 100 ft, both
    50 ft deep: `width` by 50 ft drawn inside both outlines, and the floor north of them (100 by top - 50) in neither."""
    desc = description([room("A", rect(0, 0, 50 + width, 50), use="other", lockable=False, function=fa),
                        room("B", rect(50, 0, 100, 50), use="other", lockable=False, function=fb)],
                       [door("x", (-0.25, 25), (0, 1), ("A", "outside"), exit_id="A"),
                        door("y", (100.25, 25), (0, 1), ("B", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, top + 0.5], [-0.5, top + 0.5]],
                               "inner": [[0, 0], [100, 0], [100, top], [0, top]]}]
    return desc


def _overlap_loads(desc, building=NO_MEZZANINE_OR_OUTDOORS):
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, building)
    return parts


def test_overlapping_rooms_are_recorded_with_the_floor_both_take_in_and_rooms_meeting_on_a_line_are_not():
    """GOD-194: the routes record, by room, the floor its area's outline shares with another room's; rooms drawn
    meeting on a shared line share none (float noise is not an overlap)."""
    lap = measure(_overlap_layout(20.0))["parts"]["story"][0]["more"][ROOMS_OVERLAP]
    assert lap == pytest.approx({"A": 1000.0, "B": 1000.0}), lap
    assert ROOMS_OVERLAP not in (measure(_overlap_layout(0.0))["parts"]["story"][0].get("more") or {})


def test_the_issues_overlap_gives_no_story_count_under_gordiums_reading():
    """GOD-194's case: A (business, 150 gross) and B (airport waiting, 15 gross) overlap by 1000 sq ft, and 2000 sq ft
    north of them lies in neither. Before, the story was counted 190 (the overlap counted in both rooms took the
    floor north of them out of the area outside every room), under Gordium's reading with the overlap B's: 2500/150 +
    2500/15 + 2000/15 = 316.7. Now the story's count isn't worked out (needs review), its lower reading at most the
    least any owner of the overlap gives, and B's share isn't given."""
    parts = _overlap_loads(_overlap_layout(20.0))
    story = parts["story"][0]
    why = story["not_measured"].get("story_occupant_load") or ""
    assert "overlap one another" in why and "A, B" in why, why
    least = min(2500 / 150 + 2500 / 15, 3500 / 150 + 1500 / 15)        # the overlap B's, or A's
    assert not _values(story, "story_occupant_load"), _values(story, "story_occupant_load")
    # each room's area less the floor it shares: 2500/150 + 1500/15 = 116.7, under either owner's
    assert _said_least(story) == pytest.approx(2500 / 150 + 1500 / 15, abs=1e-5) and _said_least(story) <= least, why
    assert "less the floor they share" in why, why
    for rid in ("A", "B"):                                # gross rooms: no share, so no value
        x = _space(parts, rid)
        assert not _values(x, "space_occupant_load"), (rid, _values(x, "space_occupant_load"))
        assert "overlap one another" in (x["not_measured"].get("space_occupant_load") or ""), x["not_measured"]


def test_rooms_meeting_on_a_shared_line_keep_their_storys_count():
    """No overlap (A to 50 ft, B from 50 ft): unchanged, the story counted (2500/150 + 2500/15 + 2000/15)."""
    story = _overlap_loads(_overlap_layout(0.0))["story"][0]
    assert _values(story, "story_occupant_load") == [pytest.approx(2500 / 150 + 2500 / 15 + 2000 / 15)], story


@pytest.mark.parametrize("width", [0.01, 0.5, 5.0, 20.0, 49.0])
@pytest.mark.parametrize("fa, fb", [("business", "airport_waiting"), ("business", "business"),
                                    ("library_reading_room", "business"), ("library_reading_room", "assembly_standing")])
@pytest.mark.parametrize("increase", [False, None])
def test_no_story_or_room_is_counted_under_a_reading_of_its_overlap(width, fa, fb, increase):
    """A sweep (GOD-194): any overlap, from 0.5 sq ft up, under any mix of factors, with 1004.5.1's increase ruled
    out or not: the story is never given a count (needs review, naming the rooms), its lower reading is never above
    the least any owner of the overlap gives; a gross room is given its lower reading alone (never above its area less
    the overlap), a net room its whole outline's alone (review round 1: never a reading under it to confirm)."""
    building = dict(NO_MEZZANINE_OR_OUTDOORS, occupant_load_increased=increase)
    if increase is None:
        building.pop("occupant_load_increased")
    parts = _overlap_loads(_overlap_layout(width, fa, fb), building)
    story = parts["story"][0]
    assert "overlap one another" in (story["not_measured"].get("story_occupant_load") or ""), story["not_measured"]
    f = {k: FACTORS["functions"][v]["factor"] for k, v in (("A", fa), ("B", fb))}
    a = {"A": (50 + width) * 50, "B": 2500.0}
    o = width * 50
    least = min((a["A"] - o) / f["A"] + a["B"] / f["B"], a["A"] / f["A"] + (a["B"] - o) / f["B"])
    assert not _values(story, "story_occupant_load")
    assert _said_least(story) <= least + 1e-5, (_said_least(story), least)
    for rid, fn in (("A", fa), ("B", fb)):
        got = _values(_space(parts, rid), "space_occupant_load")
        if FACTORS["functions"][fn]["area"] == "net":
            assert not got or min(got) >= a[rid] / f[rid] - 1e-9, (rid, got)   # (none: the routes stop)
        else:
            assert all(v <= (a[rid] - o) / f[rid] + 1e-9 for v in got), (rid, got)


def test_float_error_along_a_shared_line_is_not_an_overlap():
    """Review round 1: B drawn from 1e-7 ft short of A's east edge (an exported coordinate's float error, 5e-6 sq ft
    over 50 ft) shares no floor with A, so the story keeps its count."""
    desc = _overlap_layout(0.0)
    desc["rooms"] = [r if r["id"] != "B" else room("B", rect(50 - 1e-7, 0, 100, 50), use="other", lockable=False,
                                                    function="airport_waiting") for r in desc["rooms"]]
    story = _overlap_loads(desc)["story"][0]
    assert ROOMS_OVERLAP not in (story.get("more") or {}), story["more"]
    assert _values(story, "story_occupant_load"), story["not_measured"]


def test_where_an_overlap_cant_be_read_the_story_gives_no_reading(monkeypatch):
    """Review round 1: whether the rooms overlap not read (the shapes couldn't be compared): no share, and no lower
    reading either (the rooms' whole areas may count shared floor twice)."""
    import model_measurement.routes as routes

    def unreadable(*_):
        raise ValueError("no")
    monkeypatch.setattr(routes, "_overlapping", unreadable)
    story = _overlap_loads(_overlap_layout(20.0))["story"][0]
    assert story["more"][ROOMS_OVERLAP] == routes.OVERLAP_UNREAD
    assert not _values(story, "story_occupant_load"), _values(story, "story_occupant_load")
    assert story["not_measured"]["story_occupant_load"].startswith(routes.OVERLAP_UNREAD), story["not_measured"]
    assert "the lower reading" not in story["not_measured"]["story_occupant_load"], story["not_measured"]


def test_overlapping_rooms_on_a_story_with_no_outline_give_no_count_either():
    """Review round 1 (skeptic B): with no outline drawn the overlap is still read. Two standing-space rooms (5 net),
    A 80 by 50 ft and B 50 by 50 ft sharing 1500 sq ft, on a story with no outline: before, counted 1300 (the shared
    floor twice; no owner gives more than 1000). Now no count, and its lower reading (each room less what it shares,
    2500/5 + 1000/5 = 700) is never above the least any owner gives (4000/5 + 1000/5 = 1000, or 2500/5 + 2500/5)."""
    desc = _overlap_layout(30.0, "assembly_standing", "assembly_standing")
    desc.pop("story_outlines")
    story = _overlap_loads(desc)["story"][0]
    assert story["more"][ROOMS_OVERLAP] == pytest.approx({"A": 1500.0, "B": 1500.0}), story["more"]
    assert not _values(story, "story_occupant_load"), _values(story, "story_occupant_load")
    why = story["not_measured"]["story_occupant_load"]
    assert "overlap one another" in why and "700" in why, why



def _said_least(part, name="story_occupant_load"):
    """The lower reading a part's reason says (LOWER_ONLY: "... give N, the lower reading")."""
    import re
    m = re.search(r"give ([0-9][0-9,]*(?:\.[0-9]+)?), the lower reading", part["not_measured"].get(name) or "")
    assert m, part["not_measured"].get(name)
    return float(m.group(1).replace(",", ""))


def test_a_net_room_overlapping_by_a_sliver_gives_its_door_its_whole_outline():
    """Review round 2: two library rooms (50 net) sharing 0.2 sq ft (0.004 ft by 50 ft: under the routes' own stop, so
    the routes and doors are measured). A's exit door serves A alone: one figure, A's whole outline (2500.2/50),
    never a reading under it worded as other rooms that may pass."""
    parts = _overlap_loads(_overlap_layout(0.004, "library_reading_room", "library_reading_room"))
    assert parts["story"][0]["more"].get(ROOMS_OVERLAP), parts["story"][0]["more"]
    x = next(d for d in parts["means_of_egress_door"] if d["id"] == "x")
    assert _values(x, "moe_door_occupant_load") == [pytest.approx(50.004 * 50 / 50)], (
        _values(x, "moe_door_occupant_load"), x["not_measured"])


def test_overlap_words_name_the_rooms_and_say_no_share_on_a_net_only_story():
    """Review round 2: the rooms are named as the story names them (a corridor too), and a story with no gross-function
    room is never told of a gross rooms' share."""
    words = occupant_load._overlap_words({"A": 2.0, "c": 2.0}, {"A": "Office", "c": "Hall 1"}, net_only=True)
    assert "Hall 1, Office" in words and "gross-function" not in words, words
    assert occupant_load.OVERLAP_SHARE in occupant_load._overlap_words({"A": 2.0, "c": 2.0}, {})


def test_a_gross_rooms_own_load_where_its_routes_stop_is_its_area_less_what_it_shares():
    """Review round 2: two business rooms (150 gross) sharing 250 sq ft (5 ft by 50 ft: the routes stop). Each says its
    own load, the lower reading, from its area less the floor it shares, and the figure is that area's: A 2500 sq ft
    (2750 less 250), 16.67; B 2250 sq ft, 15."""
    parts = _overlap_loads(_overlap_layout(5.0, "business", "business"))
    for rid, area in (("A", 2500.0), ("B", 2250.0)):
        why = _space(parts, rid)["not_measured"]["space_occupant_load"]
        assert f"{area / 150:g}"[:6] in why and f"({area:,.1f} sq ft / 150 gross" in why, (rid, why)
        assert "from its own area less the floor it shares with another room" in why, (rid, why)



def _overlap_story(rooms, doors):
    desc = description(rooms, doors)
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    return _overlap_loads(desc)["story"][0]


def test_a_corridor_overlapping_a_room_is_named_as_the_story_names_it():
    """Review round 2 (skeptic): an office overlapping a corridor named Hall 1: the story's reason names both."""
    office = room("A", rect(0, 0, 50, 50), use="other", function="business")
    hall = room("c", rect(49, 0, 60, 70), use="corridor")
    office["name"], hall["name"] = "Office", "Hall 1"
    why = _overlap_story([office, hall], [door("x", (-0.25, 25), (0, 1), ("A", "outside"), exit_id="A")])[
        "not_measured"]["story_occupant_load"]
    assert "Hall 1, Office overlap one another" in why, why


def test_a_story_with_rooms_both_outside_its_outline_and_overlapping_gives_both_reasons():
    """Review round 2 (skeptic): B lies past the outline and overlaps A: the story says both, then its lower reading."""
    rooms = [room("A", rect(0, 0, 55, 50), use="other", function="library_reading_room"),
             room("B", rect(50, 0, 110, 50), use="other", function="business")]
    why = _overlap_story(rooms, [door("x", (-0.25, 25), (0, 1), ("A", "outside"), exit_id="A")])[
        "not_measured"]["story_occupant_load"]
    assert "outside the story's inner outline" in why and "overlap one another" in why, why



def test_a_room_marked_pass_through_adds_its_least_to_the_storys_lower_reading():
    """Review round 3: A (standing space, 5 net, marked pass-through) shares 1000 sq ft with B (library, 50 net). The
    story's lower reading takes A at its area less the floor it shares: 2500/5 + 1500/50 = 530, under the least
    either owner gives (550); A's whole outline would give 730, above it."""
    rooms = [room("A", rect(0, 0, 70, 50), use="other", lockable=False, function="assembly_standing",
                  pass_through=True),
             room("B", rect(50, 0, 100, 50), use="other", lockable=False, function="library_reading_room")]
    story = _overlap_story(rooms, [door("x", (-0.25, 25), (0, 1), ("A", "outside"), exit_id="A"),
                                   door("y", (100.25, 25), (0, 1), ("B", "outside"), exit_id="B")])
    assert _said_least(story) == pytest.approx(530), story["not_measured"]["story_occupant_load"]


def test_overlapping_rooms_on_a_story_with_no_outline_and_a_gross_room_give_both_reasons():
    """Review round 3: no outline and an overlap, a gross room among them: the story says its gross floor area isn't
    measured and that the rooms overlap (drawing them apart alone wouldn't settle it)."""
    desc = _overlap_layout(20.0)
    desc.pop("story_outlines")
    why = _overlap_loads(desc)["story"][0]["not_measured"]["story_occupant_load"]
    assert why.startswith(occupant_load.GROSS_NOT_MEASURED) and "overlap one another" in why, why



@pytest.mark.parametrize("drawn", ["none", "self_crossing"])
def test_a_room_whose_outline_isnt_read_beside_another_leaves_the_story_uncounted(drawn):
    """Review round 4: G (airport waiting, 15 gross) and N (library, 50 net) with a corridor C over N whose outline
    isn't read (none drawn, or self-crossing). Whether C overlaps N can't be told, and if 400 sq ft of N were C's the
    story is 368.7, above the 350 it was given: now no count, nor a lower reading (whether the rooms overlap isn't
    read)."""
    import model_measurement.routes as routes
    hall = room("C", rect(60, 40, 100, 70), use="corridor")
    if drawn == "none":
        hall.pop("floor", None)
        hall.pop("area_outline", None)
    else:
        hall["floor"] = [[60, 40], [100, 70], [100, 40], [60, 70]]
    rooms = [room("G", rect(0, 0, 50, 50), use="other", lockable=False, function="airport_waiting"),
             room("N", rect(50, 0, 100, 50), use="other", lockable=False, function="library_reading_room"), hall]
    story = _overlap_story(rooms, [door("x", (-0.25, 25), (0, 1), ("G", "outside"), exit_id="G"),
                                   door("y", (100.25, 25), (0, 1), ("N", "outside"), exit_id="N")])
    assert story["more"][ROOMS_OVERLAP] == routes.OVERLAP_UNREAD, story["more"]
    assert not _values(story, "story_occupant_load"), _values(story, "story_occupant_load")



def test_a_room_on_no_story_leaves_whether_the_storys_rooms_overlap_unread():
    """Review round 4 (skeptic): a corridor with no level a story reads, drawn over N, may be on this story: whether
    it overlaps N can't be told, so the story is left uncounted (it was 350, under the 368.7 if 400 sq ft are C's)."""
    import model_measurement.routes as routes
    hall = room("C", rect(60, 40, 100, 70), use="corridor")
    hall["level"] = "nowhere"
    rooms = [room("G", rect(0, 0, 50, 50), use="other", lockable=False, function="airport_waiting"),
             room("N", rect(50, 0, 100, 50), use="other", lockable=False, function="library_reading_room"), hall]
    story = _overlap_story(rooms, [door("x", (-0.25, 25), (0, 1), ("G", "outside"), exit_id="G"),
                                   door("y", (100.25, 25), (0, 1), ("N", "outside"), exit_id="N")])
    assert story["more"].get(routes.ROOMS_ON_NO_STORY), story["more"]
    assert not _values(story, "story_occupant_load"), _values(story, "story_occupant_load")
    words = story["not_measured"]["story_occupant_load"]
    assert "the room or enclosed space C, which no story holds" in words and "lower reading" not in words, words   # nor any lower reading (round 5)
    assert "couldn't be read" not in words, words     # every shape here was read: the reason is the room's level
    assert occupant_load.AREAS_OVER not in words, words   # the rooms fit in the floor (round 5 skeptic)


def test_a_room_on_no_story_keeps_the_measured_overlap_and_gives_no_gross_least():
    """Review round 5: a room on no story used to overwrite the overlap measured between A and B, and A was then
    said to be "18.333333 from its own area (the lower reading)", its whole area, above its least of 16.67. Now the
    overlap stays as measured and no gross room is given a lower reading (another room may take in its floor)."""
    import model_measurement.routes as routes
    desc = _overlap_layout(5.0, "business", "business")
    hall = room("Z", rect(200, 200, 210, 210), use="corridor")
    hall["level"] = "nowhere"
    desc["rooms"].append(hall)
    parts = _overlap_loads(desc)
    [story] = parts["story"]
    assert story["more"].get(ROOMS_OVERLAP) == pytest.approx({"A": 250.0, "B": 250.0}), story["more"]
    assert story["more"].get(routes.ROOMS_ON_NO_STORY) == ["Z"], story["more"]
    assert not _values(story, "story_occupant_load")
    for rid in ("A", "B"):
        sp = _space(parts, rid)
        why = sp["not_measured"].get("space_occupant_load", "")
        assert why and "lower reading" not in why, (rid, why)
        assert occupant_load.OWN_LOAD not in (sp.get("more") or {}), (rid, sp.get("more"))
        assert occupant_load.LEAST not in (sp.get("more") or {}), (rid, sp.get("more"))   # Z may take in more of it
        assert occupant_load.AREAS_OVER not in why, why



def test_a_room_on_no_story_beside_measured_routes_still_gives_no_share_nor_count():
    """Review round 6: a room on no story stops the routes today, but should one ever leave them measured, the
    gross rooms' share of the floor and the story's count still aren't given (it may lie over their rooms), and the
    reason names both rooms, plural."""
    desc = _overlap_layout(0.0, "business", "airport_waiting")
    parts = measure(desc)["parts"]
    [story] = parts["story"]
    story.setdefault("more", {})[ROOMS_ON_NO_STORY] = ["C", "D"]
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    assert not _values(story, "story_occupant_load"), _values(story, "story_occupant_load")
    words = story["not_measured"]["story_occupant_load"]
    assert "the rooms or enclosed spaces C, D, which no story holds" in words and "they are placed" in words, words
    assert occupant_load.AREAS_OVER not in words and "lower reading" not in words, words
    for rid in ("A", "B"):
        sp = _space(parts, rid)
        assert not (sp.get("measures") or {}).get("space_occupant_load"), (rid, sp.get("measures"))
        assert not (sp.get("readings") or {}).get("space_occupant_load"), (rid, sp.get("readings"))



# --- GOD-197: a story with no outline, 1004.5.1's increase not ruled out ------------------------------------------

def _two_rooms_on_a_floor(outline: bool, fn="library_reading_room"):
    """Two rooms (50 by 60 ft each: 6000 sq ft) on a floor 100 by 70 ft inside its walls (7000 sq ft), the outline
    drawn or not."""
    desc = description([room("A", rect(0, 0, 50, 60), use="other", lockable=False, function=fn),
                        room("B", rect(50, 0, 100, 60), use="other", lockable=False, function=fn)],
                       [door("x", (-0.25, 30), (0, 1), ("A", "outside"), exit_id="A"),
                        door("y", (100.25, 30), (0, 1), ("B", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    if outline:
        desc["story_outlines"] = [{"level": "L1",
                                   "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                                   "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    return desc


@pytest.mark.parametrize("increased", [None, True])
def test_with_no_outline_the_increase_not_ruled_out_gives_no_upper_reading_of_the_story(increased):
    """GOD-197: with no outline the story's floor isn't known, so its reading at 7 sq ft per occupant (1004.5.1) isn't
    either: before, the story was given up to 857 (its rooms' 6000 sq ft at 7), under the whole floor's 1000. Now its
    upper reading isn't worked out (needs review), its lower one (the rooms at 50 net: 120) said; the rooms' own
    readings stand (each room's floor is known)."""
    building = dict(NO_MEZZANINE_OR_OUTDOORS, occupant_load_increased=increased)
    if increased is None:
        building.pop("occupant_load_increased")
    parts = _overlap_loads(_two_rooms_on_a_floor(False), building)
    story = parts["story"][0]
    assert not _values(story, "story_occupant_load"), _values(story, "story_occupant_load")
    why = story["not_measured"]["story_occupant_load"]
    said = occupant_load.NO_FLOOR_AT_SEVEN_TAKEN if increased else occupant_load.NO_FLOOR_AT_SEVEN   # (review round 1:
    assert why.startswith(said) and _said_least(story) == pytest.approx(120), why                  # the building's words)
    assert ("states it takes" in why) is bool(increased), why
    # a room's own most takes the story's floor too (averaging, open: review round 2 of #677), so it isn't worked out
    # either, its least said; the building's words as the story's
    a = _space(parts, "A")
    assert not _values(a, "space_occupant_load"), _values(a, "space_occupant_load")
    room_why = a["not_measured"]["space_occupant_load"]
    room_said = occupant_load.DOOR_FLOOR_UNKNOWN_TAKEN if increased else occupant_load.DOOR_FLOOR_UNKNOWN
    assert room_why.startswith(room_said.split(" ({why})")[0]) and "at its least 60" in room_why, room_why


def test_with_its_outline_drawn_the_storys_increase_reads_the_whole_floor():
    """GOD-197's other side, unchanged: the outline drawn, the story's upper reading is the whole floor at 7 (1000)."""
    building = dict(NO_MEZZANINE_OR_OUTDOORS)
    building.pop("occupant_load_increased")
    story = _overlap_loads(_two_rooms_on_a_floor(True), building)["story"][0]
    assert max(_values(story, "story_occupant_load")) == pytest.approx(1000), _values(story, "story_occupant_load")


def test_with_no_outline_and_the_increase_ruled_out_the_story_keeps_its_count():
    """GOD-197: the increase ruled out, no floor at 7 is read: the story keeps its Table 1004.5 count (6000 / 50)."""
    story = _overlap_loads(_two_rooms_on_a_floor(False))["story"][0]
    assert _values(story, "story_occupant_load") == [pytest.approx(120)], story["not_measured"]



def test_a_story_with_no_outline_asks_whether_the_design_takes_the_increase():
    """GOD-197 review round 2 of #674: a story with no outline whose 1004.5.1 increase isn't ruled out is settled by
    the building's fact (not taken: its count), so the panel offers that fact's card beside the model's fix; where
    the building states it takes the increase, only the outline settles it, so no card."""
    from design_checker import ui_data
    why = occupant_load.NO_FLOOR_AT_SEVEN + " (" + occupant_load.LOWER_ONLY.format(low=120, whose="x") + ")"
    heads = _asked(why)
    assert ui_data.FIELD_HEADLINES["building.occupant_load_increased"] in heads, heads
    assert any(h.startswith("Fix the model") for h in heads), heads
    from design_checker import panel_data       # (review round 3: an outline drawn but not read, too)
    assert "isn't drawn or isn't read" in panel_data.INCREASE_WHY, panel_data.INCREASE_WHY
    # (round 5: only "doesn't take it" settles it; never "say whether ..., or draw", as though either answer did)
    assert "if the design doesn't take the increase, say so" in panel_data.INCREASE_WHY
    assert "say whether" not in panel_data.INCREASE_WHY
    taken = _asked(occupant_load.NO_FLOOR_AT_SEVEN_TAKEN)
    assert ui_data.FIELD_HEADLINES["building.occupant_load_increased"] not in taken, taken

# --- GOD-201: 1004.5.1's 7 sq ft counted over the whole floor, a door's as its story's ------------------------------

def _library_floor(outline: bool, fn="library_reading_room"):
    """Two rooms (5,970 sq ft) on a 100 by 70 ft floor (7,000 sq ft inside its walls): A leaves through B to door y,
    the story's only exit; the outline drawn or not."""
    desc = description([room("A", rect(0, 0, 49.75, 60), use="other", lockable=False, function=fn),
                        room("B", rect(50.25, 0, 100, 60), use="other", lockable=False, function=fn)],
                       [door("ab", (50, 30), (0, 1), ("A", "B")),
                        door("y", (100.25, 30), (0, 1), ("B", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    if outline:
        desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5],
                                                           [-0.5, 70.5]],
                                   "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    return desc


INCREASE_OPEN = {"mezzanines": False, "occupied_outdoor_areas": False}   # the increase not ruled out (GOD-201)


def _door(parts, did):
    return next(d for d in parts["means_of_egress_door"] if d["id"] == did)


def test_a_door_of_net_rooms_takes_the_whole_floor_at_seven_as_its_story_does():
    """GOD-201: door y serves the whole story. Before, its most at 1004.5.1's increase was its rooms' 5,970 sq ft at 7
    (852.9), under the story's own 1,000 (its 7,000 sq ft at 7), so a door rule could pass on fewer people than its
    story holds. Now it adds the floor outside the rooms at 7 too, as a door with a gross room already did, and says
    so beside the row: Gordium's reading, to confirm (the 7 sq ft limit may be averaged over the story: open)."""
    parts = _overlap_loads(_library_floor(True), INCREASE_OPEN)
    y = _door(parts, "y")
    assert max(_values(y, "moe_door_occupant_load")) == pytest.approx(1000), _values(y, "moe_door_occupant_load")
    assert max(_values(parts["story"][0], "story_occupant_load")) == pytest.approx(1000)
    from rule_format import parts as part_rules
    words = part_rules.question_words([occupant_load.FLOOR_AT_SEVEN])
    assert words in parts["story"][0]["rests_on"]["story_occupant_load"], parts["story"][0].get("rests_on")
    assert "1004.5.1 counts occupiable space (rooms, not corridors or stairs)" in words and "upper bound" in words
    # a door's words say the most either reading gives (review round 2 of #677), never the story's "whole floor"
    door_words = part_rules.question_words([occupant_load.FLOOR_AVERAGED])
    assert y["rests_on"]["moe_door_occupant_load"] == door_words, y.get("rests_on")
    # B, which A passes through: its sum takes the same floor, with the door's words (round 2: never the story's)
    b = _space(parts, "B")
    assert max(_values(b, "space_occupant_load")) == pytest.approx(1000), _values(b, "space_occupant_load")
    assert b["rests_on"]["space_occupant_load"] == door_words, b.get("rests_on")


def test_with_the_increase_ruled_out_a_door_of_net_rooms_keeps_its_rooms_count():
    """GOD-201: where the building states it doesn't take the increase, a door's load is its rooms' at their factor
    (5,970 / 50 = 119.4), as before, with no reading to confirm."""
    parts = _overlap_loads(_library_floor(True), NO_MEZZANINE_OR_OUTDOORS)
    y = _door(parts, "y")
    assert max(_values(y, "moe_door_occupant_load")) == pytest.approx(119.4), _values(y, "moe_door_occupant_load")
    assert not (y.get("rests_on") or {}).get("moe_door_occupant_load"), y.get("rests_on")


def test_with_no_outline_a_door_of_net_rooms_whose_increase_isnt_ruled_out_isnt_worked_out():
    """GOD-201: no outline, so the floor outside the rooms isn't known: the door's most at 7 can't be worked out
    (it was the rooms' 852.9), needs review saying why."""
    parts = _overlap_loads(_library_floor(False), INCREASE_OPEN)
    y = _door(parts, "y")
    assert not _values(y, "moe_door_occupant_load"), _values(y, "moe_door_occupant_load")
    why = y["not_measured"]["moe_door_occupant_load"]
    assert why.startswith(occupant_load.DOOR_FLOOR_UNKNOWN.split(" ({why})")[0]), why
    # (review round 1 of #677: no gross-function room on this story, so never "the gross-function rooms' share")
    assert "gross-function" not in why and occupant_load.FLOOR_NOT_MEASURED in why, why


def test_a_door_serving_some_of_a_storys_rooms_takes_the_averaging_bound():
    """Review round 1 of #677 (P1, two skeptics): door ab serves room A only. Were 1004.5.1's 7 sq ft limit averaged
    over the story (open), A could hold the story's whole floor at 7 (1,000) less B at its own Table 1004.5 load
    (2,985 / 50 = 59.7): 940.3, never A's floor and the floor outside the rooms at 7 alone ((2,985 + 1,030) / 7 =
    573.6), which a door rule could pass on. Its words say this reading and the fact that clears it, never "an upper
    bound" of the whole floor; with the increase ruled out it is A's own count, 59.7, with no reading."""
    from rule_format import parts as part_rules
    parts = _overlap_loads(_library_floor(True), INCREASE_OPEN)
    ab = _door(parts, "ab")
    assert max(_values(ab, "moe_door_occupant_load")) == pytest.approx(1000 - 2985 / 50), \
        _values(ab, "moe_door_occupant_load")
    words = ab["rests_on"]["moe_door_occupant_load"]
    assert words == part_rules.question_words([occupant_load.FLOOR_AVERAGED]), words
    assert "upper bound" not in words and "Occupant load increased" in words and "ordinary count" in words
    # (round 2: the permit sheets know the reading by its question)
    assert part_rules.READING_QUESTIONS[occupant_load.FLOOR_AVERAGED]["question"] == \
        part_rules.READING_QUESTIONS[occupant_load.FLOOR_AVERAGED_TAKEN]["question"] == \
        occupant_load.FLOOR_AVERAGED_QUESTION
    ruled_out = _door(_overlap_loads(_library_floor(True), NO_MEZZANINE_OR_OUTDOORS), "ab")
    assert max(_values(ruled_out, "moe_door_occupant_load")) == pytest.approx(59.7)
    assert not (ruled_out.get("rests_on") or {}).get("moe_door_occupant_load"), ruled_out.get("rests_on")



def test_a_door_whose_floor_at_seven_isnt_known_asks_whether_the_design_takes_the_increase():
    """GOD-201: a room others pass through (or a door) whose most at 7 waits on the floor outside the rooms is settled
    by the building's fact too (not taken: its rooms' count): its card, beside the model's fix."""
    from design_checker import ui_data
    heads = _asked(occupant_load.PASSED_OPEN.format(why=occupant_load.DOOR_FLOOR_UNKNOWN.format(
        why="the story's gross floor area isn't measured")))
    assert ui_data.FIELD_HEADLINES["building.occupant_load_increased"] in heads, heads
    assert any(h.startswith("Fix the model") for h in heads), heads
    taken = _asked(occupant_load.DOOR_FLOOR_UNKNOWN_TAKEN.format(why="its outline isn't drawn"))
    assert ui_data.FIELD_HEADLINES["building.occupant_load_increased"] not in taken, taken   # stated: never again



def test_a_rooms_own_load_takes_the_averaging_bound_too():
    """Review round 2 of #677 (P1, two skeptics): room A, which nobody passes through, read its own area at 7 (426.4)
    at most, though its only door carried 940.3 of its people: under averaging (open) it could hold the story's floor
    at 7 less B at its Table 1004.5 load, 940.3, so a room rule (1006.2.1's one exit, 49 or fewer) could pass on less.
    It now takes 940.3, with the averaged words; the increase ruled out, its own count (59.7); no outline: not worked
    out, saying why, its least said."""
    from rule_format import parts as part_rules
    a = _space(_overlap_loads(_library_floor(True), INCREASE_OPEN), "A")
    assert max(_values(a, "space_occupant_load")) == pytest.approx(1000 - 2985 / 50), _values(a, "space_occupant_load")
    assert a["rests_on"]["space_occupant_load"] == part_rules.question_words([occupant_load.FLOOR_AVERAGED])
    ruled_out = _space(_overlap_loads(_library_floor(True), NO_MEZZANINE_OR_OUTDOORS), "A")
    assert _values(ruled_out, "space_occupant_load") == pytest.approx([59.7])
    assert not (ruled_out.get("rests_on") or {}).get("space_occupant_load")
    open_ = _space(_overlap_loads(_library_floor(False), INCREASE_OPEN), "A")
    assert not _values(open_, "space_occupant_load"), _values(open_, "space_occupant_load")
    why = open_["not_measured"]["space_occupant_load"]
    assert why.startswith(occupant_load.DOOR_FLOOR_UNKNOWN.split(" ({why})")[0]) and "59.7" in why, why
    assert "gross-function" not in why, why


def test_where_the_building_takes_the_increase_the_averaged_words_never_ask_it_again():
    """Review round 2 of #677 (P3): the building states it takes the increase: the averaged words say the reading,
    never "if the design doesn't take 1004.5.1's increase, say so"."""
    from rule_format import parts as part_rules
    parts = _overlap_loads(_library_floor(True), {**INCREASE_OPEN, "occupant_load_increased": True})
    ab = _door(parts, "ab")
    words = ab["rests_on"]["moe_door_occupant_load"]
    assert words == part_rules.question_words([occupant_load.FLOOR_AVERAGED_TAKEN]), words
    assert "Occupant load increased" not in words and "most either reading gives" in words


def test_a_net_only_storys_reasons_never_name_the_gross_function_rooms_share():
    """Review round 2 of #677 (P3): rooms adding up to more than the floor on a story of net rooms only."""
    said = occupant_load._net_only_why(occupant_load.AREAS_OVER)
    assert "gross-function" not in said and said.startswith("the story's rooms add up to more"), said



def test_review_round_3_of_677_a_rooms_bound_where_its_routes_or_floor_arent_known():
    """Review round 3 of #677 (one skeptic each): (1) a room whose story's routes aren't measured keeps its own record
    at the averaging bound (940.3), never its own area at 7 alone (426.4); (2) with no outline its least is kept for
    the sheets' "at least" (59.7); (4) a room others pass through, its most waiting on that floor, asks nothing by hand
    (the building's fact or the outline settles it); (5) a story of net rooms whose rooms add to more than its floor:
    the door's reason never names the gross-function rooms' share."""
    from model_measurement.routes import ROUTES_NOT_MEASURED
    parts = measure(_library_floor(True))["parts"]
    for p in parts["space"]:
        p.setdefault("more", {})[ROUTES_NOT_MEASURED] = "the routes aren't measured"
    occupant_load.apply(parts, _library_floor(True), FACTORS, INCREASE_OPEN)
    rec = (_space(parts, "A").get("more") or {})[occupant_load.OWN_LOAD]
    assert rec["upper"] == pytest.approx(1000 - 2985 / 50), rec
    said = _space(parts, "A")["not_measured"]["space_occupant_load"]   # round 4: said as the story's floor, never
    assert "story's floor less the other rooms" in said and "grossed up" not in said, said   # its own grossed up
    open_ = _overlap_loads(_library_floor(False), INCREASE_OPEN)
    assert (_space(open_, "A").get("more") or {}).get(occupant_load.LEAST) == pytest.approx(59.7)
    b_why = _space(open_, "B")["not_measured"]["space_occupant_load"]
    assert occupant_load.DOOR_FLOOR_PHRASE in b_why and "by hand" not in b_why, b_why
    over = measure(_library_floor(True))["parts"]
    over["story"][0]["measures"]["story_gross_floor_area"] = 5000.0      # under the rooms' 5,970: AREAS_OVER
    occupant_load.apply(over, _library_floor(True), FACTORS, INCREASE_OPEN)
    y_why = _door(over, "y")["not_measured"]["moe_door_occupant_load"]
    assert occupant_load.DOOR_FLOOR_PHRASE in y_why and "gross-function" not in y_why, y_why


def test_a_passed_rooms_two_readings_are_named_by_who_passes_only_where_who_passes_differs():
    """GOD-190: the kitchen (classroom, 20 net) with the closet served through it (exhibit gallery, 30 net), 1004.5.1's
    increase not ruled out: 5.4 and 16.0, the same room (cl) passing at either end, so what separates them is the
    increase, never who passes. Its readings are named so and its words say "the same rooms at their most", never
    "every room whose way out may". Where a loaded room may pass but needn't, the readings stay named by who passes;
    where only rooms of no load pass, the room's own words."""
    from design_checker.occupant_load import (MEZZANINES, OUTDOOR, PASSED_LEAST, PASSED_MAY, PASSED_MOST, PASSED_MUST,
                                              PASSED_QUESTION, PASSED_SAME_QUESTION, _passed_loads)
    from rule_format import parts as part_rules
    desc = _kitchen_closet("classroom", "exhibit_gallery_museum")
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    # its story's floor drawn (40 by 20 ft): its most at the increase is that floor at 7 less the rooms it doesn't
    # serve (the corridor: none), 800 / 7 = 114.3 (GOD-201); with no outline it isn't worked out
    desc["story_outlines"] = [{"level": "L1", "outer": rect(-0.5, -0.5, 40.5, 20.5), "inner": rect(0, 0, 40, 20)}]
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"mezzanines": False, "occupied_outdoor_areas": False})
    k = _space(parts, "k")
    assert [r["named"] for r in k["readings"]["space_occupant_load"]] == [
        {PASSED_SAME_QUESTION: PASSED_LEAST}, {PASSED_SAME_QUESTION: PASSED_MOST}]
    assert _values(k, "space_occupant_load") == pytest.approx([5.4, 800 / 7], abs=0.05)
    said = k["not_measured"]["space_occupant_load"]
    assert said.startswith("given as two readings (5.4, its own with the rooms whose way out passes through it (cl), "
                           "at their least; 114.3, the same rooms at their most: where 1004.5.1's increase isn't ruled "
                           "out, at one occupant per 7 sq ft"), said
    assert "the story's whole floor at 7 less the rooms they don't include at their Table 1004.5 loads" in said, said
    assert "GOD-" not in said, said                                     # (never an issue number in the words)
    most_words = part_rules.READING_QUESTIONS[PASSED_SAME_QUESTION]["answers"][PASSED_MOST]
    assert "the story's whole floor at 7 less the rooms they don't include at their Table 1004.5 loads" in most_words
    from permit_sheets import building as sheets                      # the sheet's footnote says it too
    row = sheets.room_load(k, "classroom", FACTORS["functions"]["classroom"])
    assert row["load"] == 115 and row["footnote"].endswith(sheets.PASSED_AVERAGED), row
    # a standing-space room beside it (100 sq ft at 5 net: 20) the kitchen doesn't serve: its higher reading is its
    # rooms and the floor outside every room at 7, (800 - 100) / 7 = 100, over 800 / 7 - 20 = 94.3; the footnote
    # says the higher is at least the averaged figure, true either way (skeptic B of the merge's review)
    desc["rooms"].append(room("o", rect(25, 6.5, 35, 16.5), use="kitchen", lockable=False,
                              function="assembly_standing"))
    desc["doors"].append(door("oc", (30, 6.25), (1, 0), ("o", "c")))
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, {"mezzanines": False, "occupied_outdoor_areas": False})
    k = _space(parts, "k")
    assert max(_values(k, "space_occupant_load")) == pytest.approx(700 / 7) and 700 / 7 >= 800 / 7 - 20
    row = sheets.room_load(k, "classroom", FACTORS["functions"]["classroom"])
    assert row["load"] == 100 and "the higher is at least the story's whole floor" in row["footnote"], row
    # its words here too (they were the first layout's): 100 is its rooms and the floor outside them at 7, over the
    # averaged 94.3, so they never say the most is "up to" the averaged figure, and they name that floor at 7 (cold
    # review of #677's merge fixes)
    said = k["not_measured"]["space_occupant_load"]
    assert "100.0, the same rooms at their most: where 1004.5.1's increase isn't ruled out" in said, said
    assert ("the story's area outside every room at 7 as theirs, or, where higher, the story's whole floor at 7" in said
            and "up to" not in said and "(or a room's own factor where denser)" in said), said   # (o: 5 net, its own)
    assert "every room whose way out may" not in said
    asked = part_rules.question_words([PASSED_SAME_QUESTION])
    assert "the same rooms passing through it" in asked and "may pass" not in asked
    least = part_rules.READING_QUESTIONS[PASSED_SAME_QUESTION]["answers"][PASSED_LEAST]
    assert least.startswith("itself and the rooms passing through it")        # each answer says whose load it is
    most = part_rules.READING_QUESTIONS[PASSED_SAME_QUESTION]["answers"][PASSED_MOST]
    assert "1004.5.1's increase isn't ruled out" in most and "gross factor" in most
    assert PASSED_SAME_QUESTION in part_rules.READING_QUESTIONS

    def named(may, must, own):
        p = {"id": "k", "measures": {}, "not_measured": {}, "more": {"passed_by": {"may": may, "must": must}}}
        _passed_loads([p], {"k": (5.0, 14.3), **own}, {}, "no share", {MEZZANINES: False, OUTDOOR: False}, {}, None)
        return [r["named"] for r in p["readings"]["space_occupant_load"]], p["not_measured"]["space_occupant_load"]
    got, said = named(["d", "m"], ["d"], {"d": (5.0, 14.3), "m": (2.0, 3.0)})     # m may pass, bringing 2 to 3
    assert got == [{PASSED_QUESTION: PASSED_MUST}, {PASSED_QUESTION: PASSED_MAY}]
    assert "with every room whose way out may (d, m)" in said
    got, said = named(["cl"], ["cl"], {"cl": (0.0, 0.0)})     # only a closet of no load passes: the room's own names
    assert got == [{occupant_load.QUESTION: occupant_load.LOWER}, {occupant_load.QUESTION: occupant_load.UPPER}]
    assert said.startswith("given as two readings (5, its own at its least; 14.3, at its most"), said


def _door_beside(story: dict, roof_too: bool = False) -> str:
    """What a door another story's occupants may reach says, that story (Level 2) `story`; with `roof_too`, a level of
    no rooms read (Level 3) among them too."""
    d = {"not_measured": {"moe_door_occupant_load": "x"},
         "more": {"egress_through": {"other_levels": {"above": [["L2"]] + ([["L3"]] if roof_too else []),
                                                      "below": [], "beside": []}}}}
    occupant_load._other_stories([(d, 1.0, 2.0)], {"L2": story}, {"L2": "Level 2", "L3": "Level 3"}, {})
    return d["not_measured"]["moe_door_occupant_load"]


def _outside_story(function: str | None, increase=False) -> dict:
    """The outline layout's story (k2 outside its inner outline), k1 and k2 of `function`, measured and loaded."""
    desc = _outline_layout(110.0)
    for r in desc["rooms"][1:]:
        if function is None:
            r.pop("function", None)
        else:
            r["function"] = function
    parts = measure(desc)["parts"]
    occupant_load.apply(parts, desc, FACTORS, dict(NO_MEZZANINE_OR_OUTDOORS, occupant_load_increased=increase))
    story = parts["story"][0]
    assert story["more"].get(ROOMS_OUTSIDE) == ["k2"] and occupant_load._story_most(story)[0] is None, story
    return story


@pytest.mark.parametrize("function, increase, words", [
    ("business", False, "the gross-function rooms' share of it can't be worked out"),
    ("classroom", None, "the whole floor's reading at one occupant per 7 sq ft"),
    (None, False, None)])
def test_a_doors_other_story_held_back_is_told_by_that_storys_own_reason_never_no_rooms_read(function, increase, words):
    """Chain D's review (GOD-172 beside GOD-135): a door another story's occupants may reach, that story's load not
    worked out while a room of it lies outside its inner outline, names that story's own reason, whatever it is: the
    gross share (a gross story), the whole floor at 7 sq ft (a net-only story, the increase not ruled out), or its
    rooms' functions (none given: the outline isn't what holds it back); never "a level with no rooms read" (Gordium:
    Not a story would settle nothing), nor the lower reading's figure. A level with no story read keeps the roof's."""
    story = _outside_story(function, increase)
    why = occupant_load._story_why(story)
    assert "the lower reading" not in why and why in story["not_measured"]["story_occupant_load"], why
    if words:
        assert "(k2) lies partly or wholly outside the story's inner outline" in why and words in why, why   # GOD-173
    else:
        assert "inner outline" not in why, why
    for roof in (False, True):
        said = _door_beside(story, roof)
        assert f"(Level 2: {why})" in said and said.endswith(", so the door's isn't either"), said
        assert (occupant_load.DOOR_OTHER_ROOF in said) is roof, said


def test_a_doors_other_story_whose_outline_cant_be_read_says_so_never_that_rooms_lie_outside():
    """OUTSIDE_UNREAD (whether every room lies inside the inner outline couldn't be read): the door says that, from
    the story's own words, never that rooms lie outside."""
    story = {"id": "L2", "more": {ROOMS_OUTSIDE: OUTSIDE_UNREAD}, "measures": {},
             "not_measured": {"story_occupant_load": occupant_load._outside_words(OUTSIDE_UNREAD) +
                              occupant_load.LOWER_ONLY.format(whose="its rooms' own areas alone give", low="3.0")}}
    said = _door_beside(story)
    assert f"(Level 2: {occupant_load._outside_words(OUTSIDE_UNREAD)})" in said, said
    assert "lie partly or wholly outside" not in said and occupant_load.DOOR_OTHER_ROOF not in said, said



def test_a_corridor_and_an_other_storys_door_say_the_words_the_storys_load_rests_on():
    """GOD-203: a story's load resting on Gordium's reading (here 1004.5.1's limit counted over its whole floor, to
    confirm) carries those words to the corridor reading it and to the door another story's occupants pass, each
    once beside the row's own; a story with none adds nothing."""
    words = part_rules.question_words([occupant_load.FLOOR_AT_SEVEN])
    story = {"id": "L2", "measures": {}, "not_measured": {}, "rests_on": {"story_occupant_load": words},
             "readings": {"story_occupant_load": [{"value": 10.0}, {"value": 40.0}]}}
    corridor = {"id": "c", "measures": {}, "not_measured": {}}
    occupant_load._corridor_loads(story, [corridor], {occupant_load.OTHER_LEVELS: False})
    assert corridor["rests_on"]["corridor_occupant_load"] == words, corridor
    door = {"id": "x", "measures": {}, "not_measured": {}, "rests_on": {"moe_door_occupant_load": "its own words"},
            "more": {"egress_through": {"other_levels": {"above": [["L2"]], "one_way": True}}}}
    occupant_load._other_stories([(door, 5.0, 8.0)], {"L2": story, "L3": dict(story)}, {"L2": "Level 2"},
                                 {occupant_load.OUTDOOR: False})
    assert door["rests_on"]["moe_door_occupant_load"] == "its own words; " + words, door["rests_on"]
    assert max(r["value"] for r in door["readings"]["moe_door_occupant_load"]) == pytest.approx(48.0)
    plain = {"id": "y", "measures": {}, "not_measured": {},
             "more": {"egress_through": {"other_levels": {"above": [["L4"]], "one_way": True}}}}
    occupant_load._other_stories([(plain, 5.0, 8.0)], {"L4": {"measures": {"story_occupant_load": 3.0},
                                                              "not_measured": {}}}, {}, {occupant_load.OUTDOOR: False})
    assert "rests_on" not in plain, plain
    # by one way, only the largest story above is taken in: a smaller one's words aren't said (review round 1)
    big = {"measures": {"story_occupant_load": 60.0}, "not_measured": {}}             # over L2's most, 40
    one = {"id": "z", "measures": {}, "not_measured": {},
           "more": {"egress_through": {"other_levels": {"above": [["L2"], ["L3"]], "one_way": True}}}}
    occupant_load._other_stories([(one, 5.0, 8.0)], {"L2": story, "L3": big}, {}, {occupant_load.OUTDOOR: False})
    assert "rests_on" not in one and max(_values(one, "moe_door_occupant_load")) == pytest.approx(68.0), one
    one["more"]["egress_through"]["other_levels"]["one_way"] = False      # by more than one way: both added, said
    one.pop("readings", None)
    occupant_load._other_stories([(one, 5.0, 8.0)], {"L2": story, "L3": big}, {}, {occupant_load.OUTDOOR: False})
    assert one["rests_on"]["moe_door_occupant_load"] == words, one
    # two readings each holding "; " in their own words: never cut, each said once
    taken = part_rules.question_words([occupant_load.FLOOR_AVERAGED])
    both = {"id": "w", "rests_on": {"moe_door_occupant_load": taken}}
    occupant_load._carry_words(both, "moe_door_occupant_load", [{"rests_on": {"story_occupant_load": taken}},
                                                                 {"rests_on": {"story_occupant_load": words}}])
    assert both["rests_on"]["moe_door_occupant_load"] == taken + "; " + words, both
    # two stories each with another reading joined to the same floor reading: that one said once (review round 2)
    count, two = (part_rules.question_words([t]) for t in (occupant_load.STORY_COUNT, occupant_load.TWO_GROSS))
    shared = {"id": "v"}
    occupant_load._carry_words(shared, "moe_door_occupant_load", [
        {"rests_on": {"story_occupant_load": count + "; " + words}},
        {"rests_on": {"story_occupant_load": two + "; " + words}}])
    assert shared["rests_on"]["moe_door_occupant_load"] == "; ".join([count, words, two]), shared
    other = {"id": "t", "rests_on": {"moe_door_occupant_load": "X; Y"}}     # words no reading knows: still once
    occupant_load._carry_words(other, "moe_door_occupant_load", [{"rests_on": {"story_occupant_load": "Y"}}])
    assert other["rests_on"]["moe_door_occupant_load"] == "X; Y", other
    # below, by one way, and a level beside it (one story with the door's own): the largest group below and the
    # level beside always (review round 2)
    low_door = {"id": "u", "measures": {}, "not_measured": {},
                "more": {"egress_through": {"other_levels": {"below": [["B1"], ["B2"]], "beside": ["S"],
                                                             "one_way": True}}}}
    split = {"measures": {}, "not_measured": {}, "rests_on": {"story_occupant_load": two},
             "readings": {"story_occupant_load": [{"value": 1.0}, {"value": 2.0}]}}
    occupant_load._other_stories([(low_door, 5.0, 8.0)], {"B1": big, "B2": story, "S": split}, {},
                                 {occupant_load.OUTDOOR: False})
    assert low_door["rests_on"]["moe_door_occupant_load"] == two, low_door["rests_on"]   # B1 (60) over B2 (40)


def test_a_gross_rooms_own_words_never_say_at_7_where_the_increase_is_ruled_out():
    """#677's to-do: where 1004.5.1's increase is ruled out, a gross room's own most is its share grossed up alone."""
    fn, fb = "business", "business"
    desc = _overlap_layout(0.0, fn, fb)
    parts = measure(desc)["parts"]
    for p in parts["space"]:
        p.setdefault("more", {})[ROUTES_NOT_MEASURED_KEY] = "the routes aren't measured"
    occupant_load.apply(parts, desc, FACTORS, NO_MEZZANINE_OR_OUTDOORS)
    said = _space(parts, "A")["not_measured"]["space_occupant_load"]
    assert "grossed up (" in said and "or at one occupant per 7" not in said, said
    parts = measure(desc)["parts"]
    for p in parts["space"]:
        p.setdefault("more", {})[ROUTES_NOT_MEASURED_KEY] = "the routes aren't measured"
    occupant_load.apply(parts, desc, FACTORS, INCREASE_OPEN)
    said = _space(parts, "A")["not_measured"]["space_occupant_load"]
    assert "7 sq ft" in said, said


def _fits_run(gross: float, functions=("business", "business")):
    parts, desc = _story(gross=gross, areas=(3515.0, 3515.0), functions=functions)
    occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
    story = parts["story"][0]
    return (_values(story, "story_occupant_load"), [_values(p, "space_occupant_load") for p in parts["space"]],
            " ".join(str(w) for p in parts["story"] + parts["space"] for w in (p.get("not_measured") or {}).values()))


@pytest.mark.parametrize("functions", [("business", "business"), ("business", "classroom")])
def test_rooms_over_the_floor_by_float_noise_still_fit_and_count_as_the_rooms_floor(functions):
    """GOD-205 (from #665's `fits`, debdfe383): rooms of 7,030 sq ft on a floor measured 7,029.9999 (the noise of their
    outlines and the inner outline read apart) fit it, within FITS_SLACK (1/256 sq ft): every figure is
    given, never "add up to more", and each is the one the rooms' own 7,030 sq ft floor gives (the larger), never
    fewer people than the floor as measured would; a floor of exactly 7,030 gives the same."""
    noisy, exact = _fits_run(7030.0 - 1e-4, functions), _fits_run(7030.0, functions)
    assert noisy[0] and all(noisy[1]), noisy
    assert occupant_load.AREAS_OVER not in noisy[2], noisy[2]
    assert noisy[:2] == exact[:2], (noisy, exact)
    at_edge = _fits_run(7030.0 - occupant_load.FITS_SLACK, functions)       # over by the slack itself: fits
    assert at_edge[:2] == exact[:2] and occupant_load.AREAS_OVER not in at_edge[2], at_edge


@pytest.mark.parametrize("over", [0.01, 1.0, 2 * (1 / 256)])
def test_rooms_truly_over_the_floor_still_give_no_share(over):
    """GOD-205, the other way: rooms over the floor by more than FITS_SLACK (two of its strips, a hundredth of a
    square foot, a square foot) are rooms overflowing it (an outline over another's or the walls): no share of the floor
    is given, the story says the rooms add up to more, as before the slack."""
    story, rooms, said = _fits_run(7030.0 - over)
    assert occupant_load.AREAS_OVER in said, said
    assert not all(rooms), rooms
    assert occupant_load.FITS_SLACK == 1 / 256 and over > occupant_load.FITS_SLACK


def test_rooms_with_slivers_over_the_floor_within_the_slack_still_give_the_storys_count():
    """GOD-205 review: rooms with slivers past the inner outline (ROOMS_BEYOND), the rest within FITS_SLACK over the
    floor: the floor taken is the rooms' give or take a rounding of the slivers' sum, so the story's own count is given
    (the area outside the rooms none) beside its rooms' shares, never "add up to more" while its rooms are counted."""
    import random
    from model_measurement.routes import ROOMS_BEYOND
    rng, said = random.Random(3), []
    for _ in range(200):
        areas = tuple(round(rng.uniform(100, 900), 3) for _ in range(3))
        slivers = [rng.uniform(0.01, 0.4) for _ in areas]
        gross = sum(a - s for a, s in zip(areas, slivers)) - 1e-4
        parts, desc = _story(gross=gross, areas=areas, functions=("business", "business", "classroom"))
        parts["story"][0]["more"] = {ROOMS_BEYOND: {f"r{k}": s for k, s in enumerate(slivers)}}
        occupant_load.apply(parts, desc, FACTORS, {"occupant_load_increased": False})
        story = parts["story"][0]
        assert all(_values(p, "space_occupant_load") for p in parts["space"])
        said.append(bool(_values(story, "story_occupant_load"))
                    and occupant_load.AREAS_OVER not in str(story["not_measured"].get("story_occupant_load", "")))
    assert all(said), said.count(False)


def test_a_storys_count_within_the_slack_is_never_fewer_than_its_rooms_own():
    """GOD-205 review round 2: within FITS_SLACK the area outside the rooms is none, never a rounding below it (a count
    a hair under the rooms' own could sit just under a limit)."""
    for short in (1e-12, 1e-6, occupant_load.FITS_SLACK):
        assert occupant_load._story_law(10.0, [100], 1000.0 - short, 0.0, 1000.0) == 10.0
    assert occupant_load._story_law(10.0, [100], 1000.0 - 2 * occupant_load.FITS_SLACK, 0.0, 1000.0) is None
