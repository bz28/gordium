"""Fire ratings as the architect types them into Revit's Fire Rating parameter (the building facts' marks, PR D,
docs/decisions/2026-11-28_revit_marks_building_facts.md): read as a duration only where the text plainly says one
(model_measurement/fire_rating.py); an exit enclosure's rating the least of its bounding walls', measured only where
every piece of its boundary is a wall with a readable rating; a door's own rating; and Table 716.1(2)'s sides of each
door (in an exit enclosure's wall, or a rated corridor's). Anything not read is not measured, never a guess."""

import sys
from pathlib import Path

import pytest

from model_measurement import fire_rating
from model_measurement.routes import measure
from model_measurement.routes.stops import STOPS

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402


@pytest.mark.parametrize("text, want", [
    ("60 min", 60), ("1 HR", 60), ("1 hr.", 60), ("1-1/2 hr", 90), ("1 1/2 HR", 90), ("1 ½ hr", 90),
    ("1½ hr", 90), ("1.5 hours", 90), ("3/4 hr", 45), ("1/3 hr", 20), ("20 MIN S", 20), ("90min", 90),
    ("45 Min.", 45), ("2 Hour Fire Rated", 120), ("2 hr rating", 120), ("0 hr", 0), ("3 h", 180),
    # not a plain duration: never read, never guessed
    ("60", None), ("B", None), ("B-label", None), ("None", None), ("NR", None), ("Non-rated", None),
    ("2 HR / 90 MIN", None), ("1 3/2 hr", None), ("", None), ("   ", None), (None, None), (60, None),
    ("abc min", None), ("1 hr B-label", None), ("0.33 hr", None), ("1/0 hr", None), ("1.5 1/2 hr", None)])
def test_a_rating_reads_only_as_a_plain_duration(text, want):
    assert fire_rating.minutes(text) == want


def stair(ratings, door_rating="90 min", corridor_rating=None, exit_door=True, wall_rating="2 hr"):
    """A room 0 to 20 by 0 to 15 with one door onto a corridor 15.5 to 23.5 running 0 to 40; a stair enclosure 40.5 to
    50 by 15.5 to 23.5 entered by an exit door (exit_enclosure) from the corridor, its own door outside; an exterior
    exit at the corridor's west end. `ratings`: the stair room's boundary_ratings."""
    rooms = [room("r", rect(0, 0, 20, 15), use="workroom"), room("c", rect(0, 15.5, 40, 23.5)),
             room("st", rect(40.5, 15.5, 50, 23.5), use="other")]
    if ratings is not ...:
        rooms[2]["boundary_ratings"] = ratings
    if corridor_rating is not None:
        rooms[1]["fire_rating_hours"] = corridor_rating
    doors = [door("d", (10, 15.25), (1, 0), ("r", "c")),
             door("w", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="W"),
             door("e", (40.25, 19.5), (0, 1), ("c", "st"), **({"exit_id": "st", "kind": "exit_enclosure"}
                                                              if exit_door else {})),
             door("o", (50.25, 19.5), (0, 1), ("st", "outside"))]
    if door_rating is not None:
        doors[2]["fire_rating"] = door_rating
    if wall_rating is not None:
        doors[2]["wall_fire_rating"] = wall_rating
    d = description(rooms, doors)
    d["stairs"] = []                                       # every stair drawn (none): no room may hide a shaft
    return d


def _parts(d):
    got = measure(d)["parts"]
    return ({p["id"]: p for p in got["space"]}, {p["id"]: p for p in got["means_of_egress_door"]})


def test_an_exit_enclosure_takes_the_least_rating_of_its_walls():
    spaces, doors = _parts(stair(["2 hr", "120 min", "1 hr", "2 HR"]))
    assert spaces["st"]["measures"]["space_enclosure_rating_hours"] == 1.0
    assert spaces["st"]["measures"]["space_enclosure_rating_most_hours"] == 2.0        # review round 3 of PR D
    assert doors["e"]["measures"]["moe_door_in_exit_enclosure"] is True
    # the wall the door is in, never the enclosure's weakest wall (review round 1 of PR D)
    assert doors["e"]["measures"]["moe_door_wall_rating_hours"] == 2.0
    assert doors["e"]["measures"]["moe_door_fire_rating_hours"] == 1.5
    assert doors["d"]["measures"]["moe_door_in_exit_enclosure"] is False      # a room and a corridor


@pytest.mark.parametrize("ratings", [["2 hr", None, "2 hr"], ["2 hr", "B-label"], ["2 hr", ""], [], ..., "2 hr"])
def test_any_piece_of_the_boundary_not_read_leaves_the_enclosure_not_measured(ratings):
    # a room separation line, a curtain wall, a linked wall, a blank or unreadable rating (null or text), or the
    # boundary not given: never the least of the walls that could be read
    spaces, doors = _parts(stair(ratings))
    assert "space_enclosure_rating_hours" not in spaces["st"]["measures"]
    assert spaces["st"]["not_measured"]["space_enclosure_rating_hours"]
    assert doors["e"]["measures"]["moe_door_in_exit_enclosure"] is True       # still known an exit's door


def test_a_room_that_isnt_an_exit_has_no_enclosure_rating_asked():
    spaces, _ = _parts(stair(["2 hr"] * 4, exit_door=False))
    assert spaces["st"]["measures"]["space_is_exit"] is False
    assert "space_enclosure_rating_hours" not in spaces["st"]["measures"]
    assert spaces["st"]["not_measured"]["space_enclosure_rating_hours"].startswith("Stair") or \
        "isn't an exit stair enclosure" in spaces["st"]["not_measured"]["space_enclosure_rating_hours"]


@pytest.mark.parametrize("rating, measured", [(None, False), ("B", False), ("60", False), ("1 hr", True)])
def test_a_doors_own_rating_reads_only_as_stated(rating, measured):
    _, doors = _parts(stair(["2 hr"] * 4, door_rating=rating))
    m, why = doors["e"]["measures"], doors["e"]["not_measured"]
    if measured:
        assert m["moe_door_fire_rating_hours"] == 1.0
    else:
        assert "moe_door_fire_rating_hours" not in m and "Fire Rating" in why["moe_door_fire_rating_hours"]


def test_a_rated_corridors_door_takes_the_corridors_stated_rating():
    _, doors = _parts(stair(["2 hr"] * 4, corridor_rating=1.0))
    assert doors["d"]["measures"]["moe_door_corridor_rating_hours"] == 1.0
    assert doors["e"]["measures"]["moe_door_corridor_rating_hours"] == 1.0
    assert "moe_door_corridor_rating_hours" not in doors["o"]["measures"]     # the stair's door outside: no corridor
    _, doors = _parts(stair(["2 hr"] * 4))                                    # the corridor's rating not stated
    assert "moe_door_corridor_rating_hours" not in doors["d"]["measures"]
    assert doors["d"]["not_measured"]["moe_door_corridor_rating_hours"]


@pytest.mark.parametrize("wall, measured", [(None, None), ("2 HR", 2.0), ("B", None)])
def test_the_wall_a_door_is_in_gives_its_own_rating(wall, measured):
    _, doors = _parts(stair(["1 hr"] * 4, wall_rating=wall))
    assert doors["e"]["measures"].get("moe_door_wall_rating_hours") == measured
    if measured is None:
        assert "Fire Rating" in doors["e"]["not_measured"]["moe_door_wall_rating_hours"]


def test_an_exit_passageway_marked_corridor_is_still_an_exit_side():
    # review round 1 of PR D: a corridor-marked room entered as an exit passageway never reads as no enclosure
    d = stair(["2 hr"] * 4)
    d["rooms"][2]["use"] = "corridor"
    d["doors"][2]["exit_kind"] = "exit_passageway"
    _, doors = _parts(d)
    assert doors["e"]["measures"].get("moe_door_in_exit_enclosure") is not False


def test_a_side_read_on_another_story_leaves_the_door_not_measured():
    # review round 1 of PR D: a door on Level 2 whose side is a stair room read on Level 1 (a room drawn taller than
    # its story) never takes that room's enclosure
    d = stair(["2 hr"] * 4)
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    up = dict(d["doors"][2], id="e2", name="e2", level="L2", sides=["c2", "st"])
    d["rooms"].append(dict(d["rooms"][1], id="c2", name="c2", level="L2", floor_elevation=10))
    d["doors"].append(up)
    _, doors = _parts(d)
    assert doors["e2"]["measures"].get("moe_door_in_exit_enclosure") is not True


def test_a_door_beside_a_room_that_may_be_a_shaft_is_never_read_as_in_no_enclosure():
    # review round 2 of PR D: an unmarked stair room, a room stated not occupied, or stairs not given at all
    d = stair(["2 hr"] * 4, exit_door=False)
    del d["stairs"]
    _, doors = _parts(d)                                   # no stairs list: a stair may stand anywhere
    assert "moe_door_in_exit_enclosure" not in doors["e"]["measures"]
    d["stairs"] = []                                       # every stair drawn, none: the corridor door is in no enclosure
    _, doors = _parts(d)
    assert doors["e"]["measures"]["moe_door_in_exit_enclosure"] is False
    d["rooms"][2]["not_occupied"] = True                   # a shaft or chase: may be a shaft enclosure
    _, doors = _parts(d)
    assert "moe_door_in_exit_enclosure" not in doors["e"]["measures"]
    assert "may be a shaft" in doors["e"]["not_measured"]["moe_door_in_exit_enclosure"]


def test_every_new_reason_is_in_plain_words():
    for key in ("door_fire_rating_not_given", "door_fire_rating_not_read", "enclosure_rating_not_given",
                "enclosure_rating_gap", "enclosure_not_an_exit", "door_side_exit_unknown", "door_side_rating_unknown",
                "door_side_other_story", "exit_passageway_marked_corridor", "door_between_corridors",
                "door_between_exits", "door_wall_rating_not_given",
                "door_wall_rating_not_read", "door_side_may_be_shaft"):
        assert not any(w in STOPS[key] for w in ("boundary_ratings", "fire_rating_minutes", "space_is_exit")), key


def test_an_exit_passageway_marked_corridor_is_also_a_space_that_may_be_one():
    # review round 4 of PR D: read as a corridor its walls were never asked (1024.3), so the walls rule read "no exit
    # space"; now it is a space that may be one too, every row of it a person's check
    d = stair(["0 hr"] * 4)
    d["rooms"][2]["use"] = "corridor"
    d["doors"][2]["exit_kind"] = "exit_passageway"
    spaces, _ = _parts(d)
    p = spaces["st (as an exit passageway)"]
    assert p["measures"]["space_is_exit"] is True and "entered as an exit" in p["maybe"]
    assert "space_enclosure_rating_hours" not in p["measures"]


def test_a_door_between_two_corridors_takes_no_corridor_rating():
    # review round 4 of PR D: a door across a corridor or a horizontal exit isn't in a corridor's wall
    d = stair(["2 hr"] * 4, corridor_rating=1.0)
    d["rooms"][0]["use"] = "corridor"
    d["rooms"][0]["fire_rating_hours"] = 1.0
    _, doors = _parts(d)
    assert "moe_door_corridor_rating_hours" not in doors["d"]["measures"]
    assert "both sides" in doors["d"]["not_measured"]["moe_door_corridor_rating_hours"]


def test_a_corridor_door_into_a_room_that_may_be_a_shaft_takes_no_corridor_rating():
    # review round 4 of PR D: a shaft's wall asks its own rating (Table 716.1(2)), never the corridor row's 20 minutes
    d = stair(["2 hr"] * 4, corridor_rating=1.0)
    d["rooms"][0]["not_occupied"] = True
    _, doors = _parts(d)
    assert "moe_door_corridor_rating_hours" not in doors["d"]["measures"]
    assert "may be a shaft" in doors["d"]["not_measured"]["moe_door_corridor_rating_hours"]


def test_a_door_between_two_exits_isnt_known_in_an_enclosures_wall():
    # review round 4 of PR D: a stair into an exit passageway; 1023.3.1 may make them one enclosure, no wall between
    d = stair(["2 hr"] * 4)
    d["rooms"].append(room("xp", rect(50.5, 15.5, 60, 23.5), use="other"))
    d["doors"][3] = door("o", (50.25, 19.5), (0, 1), ("st", "xp"), exit_id="xp", kind="exit_passageway")
    _, doors = _parts(d)
    assert "moe_door_in_exit_enclosure" not in doors["o"]["measures"]
    assert "1023.3.1" in doors["o"]["not_measured"]["moe_door_in_exit_enclosure"]
    assert doors["e"]["measures"]["moe_door_in_exit_enclosure"] is True        # the corridor's door: one exit side


def test_a_stair_room_no_exit_door_enters_holds_stairs_and_reads_no_rating():
    # the skeptics' check of PR D: a stair's discharge story, its only door marked outside; a flight stands in it
    d = stair(["0 hr"] * 4, exit_door=False)
    d["stairs"] = [{"id": "f1", "level": "L1", "nosings": [[[45, 17, 1], [45, 22, 1]]]}]
    spaces, _ = _parts(d)
    st = spaces["st"]["measures"]
    assert st["space_is_exit"] is False and st["space_holds_stairs"] is True
    assert "space_enclosure_rating_hours" not in st
    assert "flight of stairs" in spaces["st"]["not_measured"]["space_enclosure_rating_hours"]
    assert spaces["r"]["measures"]["space_holds_stairs"] is False
    del d["stairs"]                           # where the flights stand not worked out: not known, never "no"
    spaces, _ = _parts(d)
    assert "space_holds_stairs" not in spaces["r"]["measures"] and spaces["r"]["not_measured"]["space_holds_stairs"]


def test_fewer_ratings_than_the_rooms_sides_leave_the_enclosure_not_measured():
    # the skeptics' check of PR D: one rating for a four-sided stair never reads as all four walls'
    spaces, _ = _parts(stair(["2 hr"]))
    assert "space_enclosure_rating_hours" not in spaces["st"]["measures"]
    assert "fewer Fire Ratings" in spaces["st"]["not_measured"]["space_enclosure_rating_hours"]


def test_a_horizontal_exit_door_takes_no_corridor_rating():
    d = stair(["2 hr"] * 4, corridor_rating=0.5)
    d["doors"][0].update(exit_kind="horizontal_exit", exit_id="r")
    _, doors = _parts(d)
    assert "moe_door_corridor_rating_hours" not in doors["d"]["measures"]
    assert "horizontal exit" in doors["d"]["not_measured"]["moe_door_corridor_rating_hours"]


def test_a_stair_hall_marked_corridor_is_also_a_space_that_may_be_a_stairs_enclosure():
    # the second skeptics' check of PR D: a stair room named "Stair Hall" accepted as a corridor, on its discharge story
    d = stair(["0 hr"] * 4, exit_door=False)
    d["rooms"][2]["use"] = "corridor"
    d["stairs"] = [{"id": "f1", "level": "L1", "nosings": [[[45, 17, 1], [45, 22, 1]]]}]
    spaces, doors = _parts(d)
    p = spaces["st (as a stair's enclosure)"]
    assert p["measures"]["space_holds_stairs"] is True and "flight of stairs" in p["maybe"]
    assert "moe_door_in_exit_enclosure" not in doors["e"]["measures"]          # never "in no enclosure"


def test_no_stairs_in_a_building_of_two_levels_is_never_taken_as_no_stair_rooms():
    # the second skeptics' check of PR D: stair rooms drawn before their flights, "no stairs" ticked
    d = stair(["2 hr"] * 4, exit_door=False)
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    spaces, doors = _parts(d)
    assert "space_holds_stairs" not in spaces["st"]["measures"]
    assert "moe_door_in_exit_enclosure" not in doors["e"]["measures"]


def _stairs_drawn(d):
    d["stairs"] = [{"id": "f1", "level": "L1", "nosings": [[[45, 17, 1], [45, 22, 1]]]}]
    return d


def _two_exits(d):
    d["rooms"].append(room("xp", rect(50.5, 15.5, 60, 23.5), use="other"))
    d["doors"][3] = door("o", (50.25, 19.5), (0, 1), ("st", "xp"), exit_id="xp", kind="exit_passageway")
    return d


def _other_story(d):
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    d["rooms"].append(dict(d["rooms"][1], id="c2", name="c2", level="L2", floor_elevation=10))
    d["doors"].append(dict(d["doors"][2], id="e2", name="e2", level="L2", sides=["c2", "st"]))
    return d


def _with(**changes):
    def make():
        d = stair(**{"ratings": ["2 hr"] * 4, **changes.get("stair", {})})
        for f in changes.get("then", ()):
            d = f(d) or d
        return d
    return make


# each reason PR D's reading can give (the fire ratings, the doors' sides, the enclosure's walls), the layout that
# gives it, and the part and measure it is given for: the routes' every-reason check (test_routes_paths.py)
FIRE_CASES = {
    "door_fire_rating_not_given": (_with(stair={"door_rating": None}), "means_of_egress_door", "e", "moe_door_fire_rating_hours"),
    "door_fire_rating_not_read": (_with(stair={"door_rating": "B"}), "means_of_egress_door", "e", "moe_door_fire_rating_hours"),
    "door_wall_rating_not_given": (_with(stair={"wall_rating": None}), "means_of_egress_door", "e", "moe_door_wall_rating_hours"),
    "door_wall_rating_not_read": (_with(stair={"wall_rating": "B"}), "means_of_egress_door", "e", "moe_door_wall_rating_hours"),
    "door_required_rating_unread": (_with(), "means_of_egress_door", "d", "moe_door_required_rating_hours"),
    "door_side_rating_unknown": (_with(), "means_of_egress_door", "d", "moe_door_corridor_rating_hours"),
    # (GOD-14: an enclosed area alone is now measured round as solid, the rooms' exits known; a door onto it not read
    # leaves the story's routes not measured, as before: floor.solid)
    "door_side_exit_unknown": (_with(stair={"corridor_rating": 1.0}, then=[lambda d: d.setdefault("unknown_spaces", []).append(
        {"id": "u", "name": "u", "level": "L1", "outline": [[0, 30], [5, 30], [5, 35], [0, 35]]}),
        lambda d: d["doors"].append({"id": "ux", "name": "ux", "level": "L1", "sides": ["u", "c"]})]),
        "means_of_egress_door", "d", "moe_door_in_exit_enclosure"),
    "door_side_may_be_shaft": (_with(then=[lambda d: d["rooms"][0].update(not_occupied=True)]),
                               "means_of_egress_door", "d", "moe_door_in_exit_enclosure"),
    "door_side_other_story": (_with(then=[_other_story, _stairs_drawn]), "means_of_egress_door", "e2", "moe_door_in_exit_enclosure"),
    "door_between_corridors": (_with(stair={"corridor_rating": 1.0}, then=[
        lambda d: d["rooms"][0].update(use="corridor", fire_rating_hours=1.0)]),
        "means_of_egress_door", "d", "moe_door_corridor_rating_hours"),
    "door_between_exits": (_with(then=[_two_exits]), "means_of_egress_door", "o", "moe_door_in_exit_enclosure"),
    "door_horizontal_exit": (_with(stair={"corridor_rating": 0.5}, then=[
        lambda d: d["doors"][0].update(exit_kind="horizontal_exit", exit_id="r")]),
        "means_of_egress_door", "d", "moe_door_corridor_rating_hours"),
    "enclosure_rating_not_given": (_with(stair={"ratings": ...}), "space", "st", "space_enclosure_rating_hours"),
    "enclosure_rating_gap": (_with(stair={"ratings": ["2 hr", None, "2 hr", "2 hr"]}), "space", "st",
                             "space_enclosure_rating_hours"),
    "enclosure_rating_short": (_with(stair={"ratings": ["2 hr"]}), "space", "st", "space_enclosure_rating_hours"),
    "enclosure_not_an_exit": (_with(), "space", "r", "space_enclosure_rating_hours"),
    "enclosure_walls_unchecked": (_with(), "space", "st", "space_enclosure_walls_complete"),
    "enclosure_unmarked_stair": (_with(stair={"exit_door": False}, then=[_stairs_drawn]), "space", "st",
                                 "space_enclosure_rating_hours"),
    "stairs_not_placed": (_with(then=[lambda d: d.pop("stairs")]), "space", "r", "space_holds_stairs"),
    "exit_passageway_marked_corridor": (_with(then=[lambda d: d["rooms"][2].update(use="corridor"),
                                                    lambda d: d["doors"][2].update(exit_kind="exit_passageway")]),
                                        "space", "st (as an exit passageway)", "maybe"),
    "stair_in_corridor": (_with(stair={"exit_door": False}, then=[lambda d: d["rooms"][2].update(use="corridor"),
                                                                  _stairs_drawn]),
                          "space", "st (as a stair's enclosure)", "maybe"),
    # GOD-95: a door onto a rated corridor whose other room carries no unit mark
    "door_not_corridor_unit": (_with(stair={"corridor_rating": 1.0}), "means_of_egress_door", "d",
                               "moe_door_corridor_unit_wall"),
}
FIRE_KEYS = set(FIRE_CASES)


@pytest.mark.parametrize("key", sorted(FIRE_CASES))
def test_each_fire_rating_reason_is_given_where_its_layout_reads(key):
    import re
    make, kind, pid, name = FIRE_CASES[key]
    got = {p["id"]: p for p in measure(make())["parts"][kind]}[pid]
    said = got["maybe"] if name == "maybe" else got["not_measured"][name]
    assert re.fullmatch(re.sub(r"\\{\w+\\}", ".+", re.escape(STOPS[key])), said), (key, said)


@pytest.mark.parametrize("given, measured", [(True, None), (False, None), ("true", None), (1, None), (None, None)])
def test_the_walls_are_never_complete_whatever_a_host_says(given, measured):
    # PR E converted: the proof is the add-in's evidence only; whatever a description says, the walls are never
    # measured complete, so the walls rule never passes
    d = stair(["2 hr"] * 4)
    if given is not None:
        d["rooms"][2]["boundary_walls_complete"] = given
    spaces, _ = _parts(d)
    st = spaces["st"]
    assert st["measures"].get("space_enclosure_walls_complete") is measured
    if measured is None:
        assert "space_enclosure_walls_complete" in st["not_measured"]
    short = stair(["2 hr"])                                   # fewer ratings than sides: never complete
    short["rooms"][2]["boundary_walls_complete"] = True
    spaces, _ = _parts(short)
    assert "space_enclosure_walls_complete" not in spaces["st"]["measures"]


# ---- GOD-95: a door between a rated corridor and a dwelling unit's room ------------------------------------------
# Expected values by hand from the layout (stair(): room r's door d onto corridor c, the stair st entered from c by an
# exit door e). BCNYS 420.2 (p.127) makes fire partitions of walls between dwelling units, or between them and
# sleeping units or other occupancies, never of a unit's wall to its own building's corridor (708.1 item 3)

KEY = "moe_door_corridor_unit_wall"


def _unit_door(**changes):
    d = stair(["2 hr"] * 4, corridor_rating=changes.pop("corridor_rating", 1.0))
    d["rooms"][0]["unit"] = changes.pop("unit", "101")
    for k, v in changes.items():
        d["rooms"][0][k] = v
    return d


def test_a_units_door_onto_a_rated_corridor_is_in_the_corridors_wall():
    _, doors = _parts(_unit_door())
    assert doors["d"]["measures"][KEY] is True
    # the stair's door, the corridor's door outside, the stair's door outside: never this measure
    for other in ("e", "w", "o"):
        assert KEY not in doors[other]["measures"] and doors[other]["not_measured"][KEY]


@pytest.mark.parametrize("changes, words", [
    ({"unit": None}, "isn't marked a dwelling unit's room"),
    ({"unit": "101, 102"}, "names"),                         # two units in one mark: not one name
    ({"not_occupied": True}, "may be an exit, holds a flight or is stated not occupied"),
    ({"corridor_rating": 0}, "isn't stated rated"),
])
def test_anything_short_of_a_rated_corridor_and_one_marked_unit_leaves_it_not_measured(changes, words):
    _, doors = _parts(_unit_door(**changes))
    assert KEY not in doors["d"]["measures"]
    assert words in doors["d"]["not_measured"][KEY]


def _flight_in_unit_room(d):
    d["stairs"] = [{"id": "f1", "level": "L1", "nosings": [[[5, 5, 1], [5, 10, 1]]]}]   # a flight standing in r
    return d


def _unit_room_an_exit(d):
    d["doors"][0].update(exit_kind="exit_enclosure", exit_id="r")                   # r entered as an exit enclosure
    return d


def _unit_mark_on_the_stair(d):
    d["rooms"][2]["unit"] = "101"                                                # the stair room st marked a unit
    return d


def _corridor_holds_a_flight(d):
    d["stairs"] = [{"id": "f1", "level": "L1", "nosings": [[[30, 17, 1], [30, 22, 1]]]}]   # a flight in corridor c
    return d


def _corridor_an_exit(d):
    d["doors"][1].update(exit_kind="exit_passageway", exit_id="c")              # c entered as an exit passageway
    return d


def _corridor_not_occupied(d):
    d["rooms"][1]["not_occupied"] = True                                       # review round 17: c may be a shaft
    return d


def _unit_room_on_another_story(d):
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    d["rooms"][0].update(level="L2", floor_elevation=10)                         # r drawn on the story above
    d["stairs"] = [{"id": "f1", "level": "L1", "nosings": [[[45, 17, 1], [45, 22, 1]]]},    # the stairs worked out,
                   {"id": "f2", "level": "L2", "nosings": [[[45, 17, 11], [45, 22, 11]]]}]  # so the story guard decides
    return d


def _unit_room_exit_unknown(d):
    d.setdefault("unknown_spaces", []).append({"id": "u", "name": "u", "level": "L1",
                                               "outline": [[0, 30], [5, 30], [5, 35], [0, 35]]})
    d["doors"].append({"id": "ux", "name": "ux", "level": "L1", "sides": ["u", "r"]})   # r's exit not known
    return d


@pytest.mark.parametrize("change, door_id", [
    (_flight_in_unit_room, "d"), (_unit_room_an_exit, "d"), (_unit_mark_on_the_stair, "e"),
    (_corridor_holds_a_flight, "d"), (_corridor_an_exit, "d"), (_unit_room_on_another_story, "d"),
    (_unit_room_exit_unknown, "d"), (_corridor_not_occupied, "d")])
def test_an_exit_a_flight_or_another_story_on_either_side_leaves_it_not_measured(change, door_id):
    # review round 1 of GOD-95: each guard pinned on its own (a stair enclosure's door never reads as a unit's)
    d = change(_unit_door())
    _, doors = _parts(d)
    assert KEY not in doors[door_id]["measures"], change.__name__
    assert doors[door_id]["not_measured"][KEY], change.__name__
    if change is _unit_room_on_another_story:                       # review round 3: the story guard itself
        assert "door's story" in doors[door_id]["not_measured"][KEY]


def test_a_corridor_carrying_a_unit_mark_is_a_units_own_hall():
    d = _unit_door()
    d["rooms"][1]["unit"] = "101"
    _, doors = _parts(d)
    assert KEY not in doors["d"]["measures"]
    assert "carries a unit mark" in doors["d"]["not_measured"][KEY]


def test_where_the_stairs_stand_isnt_known_it_isnt_measured():
    d = _unit_door()
    del d["stairs"]                                          # stairs not given: any room may hold a flight
    _, doors = _parts(d)
    assert KEY not in doors["d"]["measures"]


def test_a_horizontal_exit_door_is_never_a_corridors():
    d = _unit_door()
    d["doors"][0]["exit_kind"] = "horizontal_exit"
    _, doors = _parts(d)
    assert KEY not in doors["d"]["measures"]
    assert "marked a horizontal exit" in doors["d"]["not_measured"][KEY]    # its own guard (review round 4)


def test_the_new_reason_is_in_plain_words():
    assert not any(w in STOPS["door_not_corridor_unit"] for w in ("fire_rating_hours", "space_is_exit", "_"))
    assert "on this" not in STOPS["door_required_rating_unread"]          # review round 5: says what it means
    assert "unit" not in STOPS["door_required_rating_unread"]   # round 6: shown on exit-enclosure doors too
