"""A room or space left out of a story's routes (not read, floor with no slab under it, an enclosed space with no room)
is taken as SOLID (floor.solid; routes._solid_withheld): an obstacle no route enters, its doors kept as closed recesses
on the sides read, so every door's jambs keep their 12-in rings. One unreadable room no longer turns every route figure
on its floor into "needs review" (GOD-14: the four-unit apartment's first floor, one room).

The safety argument, pinned at each boundary:
- a figure measured round the solid room is never shorter than the real one (the real routes may also cross it), so a
  space's common path is a sound CEILING: a pass on an at-most limit holds, a fail needs review;
- where every room left out is stated end-only, no route crosses it, so the other rooms' figures are EXACT (a fail too);
- the story's own figures may have their farthest point inside the room left out: never a verdict, the room named;
- a room whose way out must cross the room left out has no figure: needs review, never a pass;
- the door into the room left out keeps its jambs' rings (the 52.7 ft read where 53.8 is true, on main's tracing).
Each test fails if the change is undone."""

import sys
from pathlib import Path

from model_measurement.routes import SOLID, measure
from model_measurement.routes.floor import UNREAD_SIDES, read, solid
from model_measurement.routes.stops import STOPS
from rule_format.parts import rows

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402


def _sampled(p):
    """A space's sampled common path (in `more`); the rules read only what is proved of it (GOD-152)."""
    return p["more"]["space_common_path"]["figure"]


def _read(p):
    """Whether the rules read the space's common path: its value, or the most it can be (GOD-152)."""
    return "space_common_path" in p["measures"] or "space_common_path" in (p.get("bounds") or {})


def _corridor(u_marks=None, unread=True, extra_rooms=(), extra_doors=()):
    """A corridor c (0-60 by 10.5-14) with an exit at each end (A west, B east); off its south side office a (0-10),
    the room u (10.5-20.5) and office b (21-31), each by one door. Routes from a to exit B pass u's door. `u_marks`:
    u's marks (default: lockable, so stated end-only); `unread`: u's `obstructions` left out (the four-unit's
    "what stands on its floor isn't given")."""
    u = room("u", rect(10.5, 0, 20.5, 10), **({"use": "other", "lockable": True} | (u_marks or {})))
    if unread:
        del u["obstructions"]
    rooms = [room("a", rect(0, 0, 10, 10), use="other"), u, room("b", rect(21, 0, 31, 10), use="other"),
             room("c", rect(0, 10.5, 60, 14), use="corridor")]
    doors = [door("ac", (5, 10.25), (1, 0), ("a", "c")), door("uc", (15, 10.25), (1, 0), ("u", "c")),
             door("bc", (26, 10.25), (1, 0), ("b", "c")),
             door("cA", (-0.25, 12.25), (0, 1), ("c", "outside"), exit_id="A"),
             door("cB", (60.25, 12.25), (0, 1), ("c", "outside"), exit_id="B")]
    return description(rooms + list(extra_rooms), doors + list(extra_doors))


READ_ONLY = "measured on the rooms read only (u isn't read): "   # review round 5 of #498


def _parts(desc):
    got = measure(desc)["parts"]
    return got["story"][0], {p["id"]: p for p in got["space"]}, {p["id"]: p for p in got["corridor"]}


def _rule(check, kind="space"):
    return {"id": "synthetic.solid", "kind": "rule", "topic": "egress", "title": "SYNTHETIC", "for_each": kind,
            "when_none": "not_applicable", "check": check}


def _outcome(rule, part, kind="space"):
    [row] = [r for r in rows(rule, {kind: [part]}, {}, {}) if r.get("id") == part["id"]]
    return row["outcome"]


def test_one_unread_room_off_a_corridor_leaves_the_other_rooms_their_verdicts():
    # all read: a's and b's figures, the story's too
    story0, spaces0, corridors0 = _parts(_corridor(unread=False))
    for rid in ("a", "b"):
        assert _read(spaces0[rid]) and "space_exit_count" in spaces0[rid]["measures"]
    # u not read (stated end-only, lockable): before, every route figure of the story needed review; now a's and b's
    # are measured round u's closed door, exactly as when u is read (no route crosses a room that can be locked)
    floor = read(_corridor()).stories["L1"]
    assert floor.stops and "uc" in floor.closed and floor.closed["uc"].face.keys() == {"c"}
    held = solid(floor)
    assert held is not None and held.exact and set(held.gone) == {"u"} and held.beside == {"c"}
    story, spaces, corridors = _parts(_corridor())
    for rid in ("a", "b"):
        assert spaces[rid]["measures"]["space_exit_count"] == spaces0[rid]["measures"]["space_exit_count"], rid
        assert _sampled(spaces[rid]) == _sampled(spaces0[rid]), rid           # the same figure, the same bound
        assert spaces[rid]["bounds"] == spaces0[rid]["bounds"], rid            # (at most its travel: GOD-152)
    # as sound as with u read: a pass at every value up to the bound (GOD-152); under the greatest point measured, a
    # fail on Gordium's reading, to confirm (GOD-159: u's door is closed, so a's figures are exact)
    most = spaces["a"]["bounds"]["space_common_path"]["at_most"]
    assert _outcome(_rule(f"space_common_path <= {most + 1}"), spaces["a"]) == "pass"
    assert _outcome(_rule(f"space_common_path <= {_sampled(spaces['a']) - 1}"), spaces["a"]) == "fail"
    assert spaces["a"]["bounds"]["space_common_path"]["at_least"] > _sampled(spaces["a"]) - 1
    # the corridor's dead ends too (u has no other door: the dead ends' second reading can't change)
    assert corridors["c"]["measures"] == corridors0["c"]["measures"]
    # the story says how it was measured, and u's own part needs review, naming why
    assert story["more"][SOLID]["exact"] is True and set(story["more"][SOLID]["left_out"]) == {"u"}
    assert spaces["u"]["not_measured"]["space_common_path"].startswith("the room u isn't read")
    assert "what stands on its floor" in spaces["u"]["more"]["routes_not_measured"]
    # its occupant load stays its own, never the space's: whose egress passes through it isn't known (u's may)
    assert spaces["a"]["more"]["routes_not_measured"].startswith("the story's routes are measured round u")


def test_a_room_that_may_be_crossed_gives_ceilings_a_pass_holds_and_a_fail_needs_review():
    # u marked a corridor (a route may cross it) and not read: a's common path is only the most it can be
    _, spaces0, _ = _parts(_corridor(u_marks={"use": "corridor", "lockable": False}, unread=False))
    a0 = _sampled(spaces0["a"])
    floor = read(_corridor(u_marks={"use": "corridor", "lockable": False})).stories["L1"]
    assert solid(floor).exact is False
    story, spaces, corridors = _parts(_corridor(u_marks={"use": "corridor", "lockable": False}))
    a = spaces["a"]
    assert "space_common_path" not in a["measures"] and a["bounds"]["space_common_path"]["at_most"] >= a0 - 1e-9
    assert "may cross u" in a["not_measured"]["space_common_path"]
    most = a["bounds"]["space_common_path"]["at_most"]                             # its travel figure (GOD-152)
    assert "no longer than this space's travel distance" in a["bounds"]["space_common_path"]["why"]
    assert most > a0 + 1                     # never the sampled figure: the travel figure (review round 3 of #606)
    assert _outcome(_rule(f"space_common_path <= {most + 1}"), a) == "pass"        # holds at every value up to it
    assert _outcome(_rule(f"space_common_path <= {a0 - 1}"), a) == "needs_review"  # a real route may be shorter
    # its exits: every door of a reaches one among the rooms read, so its count stands (more floor never takes a
    # route away); the rooms it passes through, not known (a route may cross u)
    assert a["measures"]["space_exit_count"] == 1
    assert "space_egress_through_other_room" not in a["measures"]
    # the corridor beside u: its dead ends as without routes (u may be the way out of one)
    assert "corridor_dead_end_length" not in corridors["c"]["measures"]


def test_a_solid_storys_ceiling_under_a_point_measured_is_never_sent(monkeypatch):
    """A travel figure under the common path's greatest sample (a real point's) can't bound it: no ceiling on the
    solid story either, the room's common path then needs review (review round 3 of #606)."""
    import model_measurement.routes as routes_module
    monkeypatch.setattr(routes_module, "_proved_at_most", lambda routes, rid: {"at_most": 0.5})
    _, spaces, _ = _parts(_corridor(u_marks={"use": "corridor", "lockable": False}))
    a = spaces["a"]
    assert "space_common_path" not in (a.get("bounds") or {}) and "space_common_path" not in a["measures"]
    assert _outcome(_rule("space_common_path <= 1000"), a) == "needs_review"


def test_the_storys_farthest_point_may_be_in_the_unread_room_so_story_figures_stay_review_naming_it():
    for marks in (None, {"use": "corridor", "lockable": False}):
        story, _, _ = _parts(_corridor(u_marks=marks))
        for m in ("egress_travel_distance", "common_path_of_travel", "egress_travel_from_room_door",
                  "story_exit_count", "exit_remoteness_ratio"):
            assert m not in story["measures"], m
            assert "farthest point may lie in u" in story["not_measured"][m]
        # however generous the limit: never a pass (nor a fail)
        assert _outcome(_rule("egress_travel_distance <= 1000", "story"), story, "story") == "needs_review"
        assert _outcome(_rule("egress_travel_distance <= 1", "story"), story, "story") == "needs_review"
        assert "egress_travel_distance" not in story["more"]          # never worked out, so never shown as one


def test_a_room_whose_way_out_must_cross_the_unread_room_needs_review_never_a_pass():
    # hall h (40-50 by 0-10) opens only into u's east side... here: office d off hall h, and h's only door is into u,
    # which opens onto the corridor: d's routes must cross u. u marked a corridor (may be crossed), not read
    def layout(unread):
        desc = _corridor(u_marks={"use": "corridor", "lockable": False}, unread=unread,
                         extra_rooms=[room("h", rect(10.5, -14, 20.5, -0.5), use="corridor"),
                                      room("d", rect(21, -14, 31, -0.5), use="other")],
                         extra_doors=[door("hu", (15, -0.25), (1, 0), ("h", "u")),
                                      door("dh", (20.75, -7), (0, 1), ("d", "h"))])
        return desc
    _, spaces0, _ = _parts(layout(False))
    assert _read(spaces0["d"])                                        # read: d's route runs through h and u
    _, spaces, _ = _parts(layout(True))
    d = spaces["d"]
    assert "space_common_path" not in d["measures"] and "space_common_path" not in (d.get("bounds") or {})
    assert "space_exit_count" not in d["measures"]
    for limit in (1, 1000):
        assert _outcome(_rule(f"space_common_path <= {limit}"), d) == "needs_review"
        assert _outcome(_rule("space_exit_count >= 1"), d) == "needs_review"
    # stated end-only (no route crosses u, so d has none either way): never a pass on a figure from it
    desc = layout(True)
    [u] = [r for r in desc["rooms"] if r["id"] == "u"]
    u.update(use="other", lockable=True)
    _, spaces, _ = _parts(desc)
    assert _outcome(_rule("space_common_path <= 1000"), spaces["d"]) != "pass"


def _jamb_layout(how):
    """Review round 1 of the left-out PR: office a's door into y near its corner, y left out; a's common path is 53.8 ft
    with y's door's jambs' rings standing, 52.7 ft with the door deleted."""
    y = room("y", rect(10.5, 0, 20.5, 10), use="other", lockable=True,
             unconfirmed=[rect(10.5, 0, 20.5, 10)] if how == "unconfirmed" else ())
    if how == "unread":
        del y["obstructions"]
    rooms = [room("a", rect(0, 0, 10, 10), use="other", lockable=False), y,
             room("c", rect(0, 10.5, 40, 14), use="corridor")]
    return description(rooms, [door("ac", (1.5, 10.25), (1, 0), ("a", "c")), door("ay", (10.25, 2.5), (0, 1), ("a", "y")),
                               door("ce", (40.25, 12), (0, 1), ("c", "outside"), exit_id="ce")])


def test_the_door_into_the_unread_room_keeps_its_jambs_clearance():
    own = _parts(_jamb_layout("read"))[1]["a"]["measures"]["space_common_path"]
    assert 53.7 < own < 53.9
    for how in ("unconfirmed", "unread"):
        a = _parts(_jamb_layout(how))[1]["a"]
        assert a["measures"]["space_common_path"] == own, how      # never 52.7: the door's rings stand
        assert _outcome(_rule("space_common_path <= 53"), a) == "fail"
        assert _outcome(_rule("space_common_path <= 54"), a) == "pass"


def test_what_the_solid_reading_refuses_stays_as_before():
    # an exit door onto the room left out (it may be one exit with another): nothing measured
    desc = _corridor(extra_doors=[door("uX", (15, -0.25), (1, 0), ("u", "outside"), exit_id="X")])
    assert solid(read(desc).stories["L1"]) is None
    assert "space_common_path" not in _parts(desc)[1]["a"]["measures"]
    # an opening with no door onto it (its ends' corners are rings the solid floor lacks)
    desc = _corridor(u_marks={"use": "corridor", "lockable": False})
    desc["passages"] = [{"rooms": ["u", "c"], "line": [[11, 10.25], [12, 10.25]]}]
    assert solid(read(desc).stories["L1"]) is None
    # a door left out whose own geometry isn't read (its jambs aren't known)
    desc = _corridor(extra_doors=[{"id": "dx", "name": "dx", "level": "L1", "sides": ["a", "b"]}])
    assert solid(read(desc).stories["L1"]) is None
    # a door into a stair from a lobby left out (an exit door onto it: the stair may be one exit with another
    # through it). A true vestibule group behind a stair: test_a_lobby_left_out_joined_to_a_stair_...
    desc = _corridor(u_marks={"use": "lobby", "lockable": False},
                     extra_rooms=[room("s", rect(10.5, -14, 20.5, -0.5), use="other")],
                     extra_doors=[door("su", (15, -0.25), (1, 0), ("u", "s"), exit_id="s", kind="exit_enclosure")])
    assert solid(read(desc).stories["L1"]) is None
    # a stop of the whole story: as before
    desc = _corridor(extra_rooms=[room("z", rect(1, 1, 3, 3), use="other")])
    assert solid(read(desc).stories["L1"]) is None


def test_the_door_onto_an_unread_room_says_what_it_said_and_is_kept_only_when_its_own_geometry_is_read():
    floor = read(_corridor()).stories["L1"]
    assert STOPS["door_side"].format(name="uc", side="u", what=UNREAD_SIDES[1]) in floor.stops
    assert set(floor.closed) == {"uc"} and "uc" in floor.left_out_doors
    # a door whose other side is read but not in its wall: that side's stop came first only if it was first, as before
    desc = _corridor(extra_doors=[door("ua", (11, 5), (0, 1), ("u", "a"))])      # not on a's outline
    floor = read(desc).stories["L1"]
    assert STOPS["door_side"].format(name="ua", side="u", what=UNREAD_SIDES[1]) in floor.stops
    assert "ua" not in floor.closed and solid(floor) is None


def test_the_unread_rooms_marks_are_read_strictly():
    from model_measurement.routes.floor import _stated_end_only
    assert _stated_end_only({"sleeping": True})
    assert _stated_end_only({"use": "closet"})
    assert _stated_end_only({"lockable": True, "use": "other"})
    assert _stated_end_only({"use": "other", "lockable": False, "pass_through": False})
    assert not _stated_end_only({"use": "other", "lockable": False})                # crossing not stated
    assert not _stated_end_only({"use": "corridor", "lockable": False, "pass_through": False})
    assert not _stated_end_only({"lockable": "yes", "use": "other"})                 # not a plain yes or no
    assert not _stated_end_only({"lockable": True, "pass_through": True})            # refused when read
    assert not _stated_end_only({"use": "kitchenette", "lockable": True})            # a use not on the list
    # unmarked: a ceiling only, never exact
    assert solid(read(_corridor(u_marks={"use": None, "lockable": None, "pass_through": None})).stories["L1"]).exact \
        is False


def test_a_reading_to_confirm_on_the_story_still_holds_every_figure_measured_round_the_room():
    # a change in level of 1/4 in or less walked as one floor in b: every figure measured on the story stands on that
    # reading (routes._confirm_level_changes), the solid story's too, so a pass on it waits on the reading
    def layout(marks):
        desc = _corridor(u_marks=marks)
        [b] = [r for r in desc["rooms"] if r["id"] == "b"]
        b["level_change_reading"] = "a 1/8 in step at its door"
        return desc
    _, spaces, _ = _parts(layout(None))                       # exact
    a = spaces["a"]
    figure = _sampled(a)
    assert "1/8 in step" in a["confirm"]["space_common_path"]
    assert _outcome(_rule(f"space_common_path <= {figure + 1}"), a) == "needs_review"
    # a ceiling is never sent beside a reading to confirm (rule_format's bounds read no `confirm`)
    _, spaces, _ = _parts(layout({"use": "corridor", "lockable": False}))
    assert "bounds" not in spaces["a"] and "space_common_path" not in spaces["a"]["measures"]
    assert _outcome(_rule("space_common_path <= 1000"), spaces["a"]) == "needs_review"


def test_a_high_top_reading_on_the_story_holds_its_figures_and_sends_no_ceiling():
    # RT-28: a top higher than 4 ft walked round in b (`high_top_reading`): every figure on the story stands on that
    # reading, and no ceiling is sent beside it (rule_format's bounds read no `confirm`: a proven pass under a ceiling
    # walked round the top would skip the reading)
    def layout(marks):
        desc = _corridor(u_marks=marks)
        [b] = [r for r in desc["rooms"] if r["id"] == "b"]
        b["high_top_reading"] = 'GenericModel "Loft" has a flat top 90 in above its floor, 24 in or more across'
        return desc
    _, spaces, _ = _parts(layout(None))                       # exact
    a = spaces["a"]
    assert "flat top 90 in" in a["confirm"]["space_common_path"]
    assert _outcome(_rule(f"space_common_path <= {_sampled(a) + 1}"), a) == "needs_review"
    _, spaces, _ = _parts(layout({"use": "corridor", "lockable": False}))
    assert "bounds" not in spaces["a"] and "space_common_path" not in spaces["a"]["measures"]
    assert _outcome(_rule("space_common_path <= 1000"), spaces["a"]) == "needs_review"
    # round 2 of its review: a room read but left out (u, part of its floor on no slab) whose reading is said on the
    # story all the same: no ceiling beside it either (the gate reads the whole story, never the solid one, where u is
    # gone)
    desc = _corridor(u_marks={"use": "corridor", "lockable": False}, unread=False)
    [u] = [r for r in desc["rooms"] if r["id"] == "u"]
    u["high_top_reading"] = 'GenericModel "Deck" has a flat top 66 in above its floor, 24 in or more across'
    u["floor_unconfirmed"] = [[list(p) for p in rect(11, 1, 14, 4)]]
    _, spaces, _ = _parts(desc)
    assert "bounds" not in spaces["a"]
    assert _outcome(_rule("space_common_path <= 1000"), spaces["a"]) == "needs_review"


def test_a_closet_whose_way_out_is_through_the_unread_room_needs_review_never_a_count_of_none():
    # closet s opens only into u (stated end-only, so no one else's route crosses it, but s's own runs through it as
    # the room it serves: decision 1a). Read, s has a way out; u not read, s's exits aren't known, never 0 (a fail)
    def layout(unread):
        return _corridor(u_marks={"use": "other", "lockable": False, "pass_through": False}, unread=unread,
                         extra_rooms=[room("s", rect(10.5, -6, 20.5, -0.5), use="closet")],
                         extra_doors=[door("su", (15, -0.25), (1, 0), ("s", "u"))])
    _, spaces0, _ = _parts(layout(False))
    assert spaces0["s"]["measures"]["space_exit_count"] == 1
    held = solid(read(layout(True)).stories["L1"])
    assert held.exact and "s" in held.beside
    _, spaces, _ = _parts(layout(True))
    s = spaces["s"]
    assert "space_exit_count" not in s["measures"] and "space_common_path" not in s["measures"]
    assert "has a door onto u" in s["not_measured"]["space_exit_count"]
    assert _outcome(_rule("space_exit_count >= 1"), s) == "needs_review"
    # the other rooms keep their exact figures
    assert _sampled(spaces["a"]) == _sampled(spaces0["a"]) and spaces["a"].get("bounds") == spaces0["a"].get("bounds")


def test_a_lobby_left_out_joined_to_a_stair_through_an_opening_between_rooms_read_is_refused():
    # review round 1 of #498 (a false pass): lobby g (left out) opens into lobby m, m into lobby l by an opening, l
    # into stair s, which the corridor enters: a group behind the stair, every room of it a lobby. The search for a
    # vestibule followed doors only, so it never reached s, and the solid story read exit rooms such a group may join
    # as separate exits. Now it follows openings too: nothing measured, as before
    def chain(unread):
        d = _corridor(unread=False,
                      extra_rooms=[room("s", rect(31.5, 0, 41, 10), use="other", lockable=True),
                                   room("l", rect(31.5, -14, 41, -0.5), use="lobby"),
                                   room("m", rect(41, -14, 50.5, -0.5), use="lobby"),
                                   room("g", rect(51, -14, 60, -0.5), use="lobby")],
                      extra_doors=[door("cs", (36, 10.25), (1, 0), ("c", "s"), exit_id="s", kind="exit_enclosure"),
                                   door("sl", (36, -0.25), (1, 0), ("s", "l")),
                                   door("mg", (50.75, -7), (0, 1), ("m", "g"))])
        d["passages"] = [{"rooms": ["l", "m"], "line": [[41, -10], [41, -4]]}]
        if unread:
            [g] = [r for r in d["rooms"] if r["id"] == "g"]
            del g["obstructions"]
        return d
    assert not read(chain(False)).stories["L1"].stops
    assert solid(read(chain(True)).stories["L1"]) is None
    a = _parts(chain(True))[1]["a"]
    assert "space_common_path" not in a["measures"] and "bounds" not in a
    assert _outcome(_rule("space_common_path <= 1000"), a) == "needs_review"


def test_exit_rooms_the_solid_story_joins_otherwise_than_the_whole_story_are_refused():
    # stairs S1 and S2 open into lobby V, which has a door out; office w (left out, lockable: no vestibule) opens into
    # V too. Read whole, V and w are no vestibule (w is occupied): two exits. With w not read the story's own reading
    # (its door into w not read) joins S1 and S2 as one; the solid story, seeing w beside V, doesn't. Whatever a part
    # left out may join, the exits counted round it aren't known: nothing measured, as before (review round 1 of #498)
    def two(unread):
        d = _corridor(unread=False,
                      extra_rooms=[room("S1", rect(31.5, 0, 40, 10), use="other", lockable=True),
                                   room("S2", rect(40.5, 0, 50, 10), use="other", lockable=True),
                                   room("w", rect(50.5, 0, 58, 10), use="other", lockable=True),
                                   room("V", rect(31.5, -8, 58, -0.5), use="lobby")],
                      extra_doors=[door("e1", (35, 10.25), (1, 0), ("c", "S1"), exit_id="S1", kind="exit_enclosure"),
                                   door("e2", (45, 10.25), (1, 0), ("c", "S2"), exit_id="S2", kind="exit_enclosure"),
                                   door("v1", (35, -0.25), (1, 0), ("S1", "V")),
                                   door("v2", (45, -0.25), (1, 0), ("S2", "V")),
                                   door("wv", (54, -0.25), (1, 0), ("w", "V")),
                                   door("vo", (45, -8.25), (1, 0), ("V", "outside"), exit_id="vo")])
        if unread:
            [w] = [r for r in d["rooms"] if r["id"] == "w"]
            del w["obstructions"]
        return d
    assert read(two(False)).stories["L1"].exit_alias == {}
    floor = read(two(True)).stories["L1"]
    assert floor.exit_alias == {"S2": "S1"}
    assert solid(floor) is None


def test_a_closet_behind_a_closet_beside_the_unread_room_needs_review_never_a_count_of_none():
    # review round 1 of #498 (a false fail labelled exact): closet s2 opens only into closet s1, s1 only into u
    # (stated end-only). Read, s2's way out runs through s1 and u (decision 1a's chain); u not read, s2 reached no
    # exit, an exit count of 0 kept as exact. Now withheld, naming u
    def layout(unread):
        return _corridor(u_marks={"use": "other", "lockable": False, "pass_through": False}, unread=unread,
                         extra_rooms=[room("s1", rect(10.5, -6, 20.5, -0.5), use="closet"),
                                      room("s2", rect(10.5, -12, 20.5, -6.5), use="closet")],
                         extra_doors=[door("su", (15, -0.25), (1, 0), ("s1", "u")),
                                      door("ss", (15, -6.25), (1, 0), ("s2", "s1"))])
    _, spaces0, _ = _parts(layout(False))
    assert spaces0["s2"]["measures"]["space_exit_count"] == 1
    held = solid(read(layout(True)).stories["L1"])
    assert held.exact and "s1" in held.beside and held.behind == {"s2"}
    _, spaces, _ = _parts(layout(True))
    s2 = spaces["s2"]
    assert "space_exit_count" not in s2["measures"] and "space_common_path" not in s2["measures"]
    assert s2["not_measured"]["space_exit_count"].startswith("s2 reaches no exit among the rooms read but by way of u (which isn't read) "
                                                         "or a room beside it")
    assert _outcome(_rule("space_exit_count >= 1"), s2) == "needs_review"
    assert _sampled(spaces["a"]) == _sampled(spaces0["a"]) and spaces["a"].get("bounds") == spaces0["a"].get("bounds")
    # the story says so in plain words (review round 2 of #498)
    label = _parts(layout(True))[0]["more"][SOLID]["label"]
    assert "a room reached only through such a closet" in label and "a room with a door or opening that reaches no exit among the rooms read" in label
    assert "occupant load is its own only" in label


def test_a_room_with_no_door_at_all_keeps_its_true_count_of_none():
    # review round 2 of #498: a room with no door or opening reaches no exit, read whole or round u alike: its 0 is
    # its own, never held back as "its way out may run through u"
    desc = _corridor(extra_rooms=[room("z", rect(40, 0, 50, 10), use="other", lockable=False)])
    _, spaces0, _ = _parts(_corridor(unread=False, extra_rooms=[room("z", rect(40, 0, 50, 10), use="other",
                                                                      lockable=False)]))
    z0 = spaces0["z"]
    _, spaces, _ = _parts(desc)
    z = spaces["z"]
    assert z["measures"].get("space_exit_count") == z0["measures"].get("space_exit_count")
    assert "u" not in (z["not_measured"].get("space_exit_count") or "")
    label = _parts(desc)[0]["more"][SOLID]["label"]           # and the story's label says so (review round 3)
    assert "a room with a door or opening that reaches no exit among the rooms read" in label


def test_a_room_that_reaches_no_exit_round_the_unread_room_is_never_given_a_count_of_none():
    # offices o and p joined by an opening, o's only door into u (stated end-only): round u neither reaches an exit
    # (an opening, so neither is a closet's chain, `behind`). Their way out may be through u: never 0, a fail
    def layout():
        d = _corridor(u_marks={"use": "other", "lockable": False, "pass_through": False},
                      extra_rooms=[room("o", rect(10.5, -12, 20.5, -0.5), use="other", lockable=False),
                                   room("p", rect(20.5, -12, 30, -0.5), use="other", lockable=False)],
                      extra_doors=[door("ou", (15, -0.25), (1, 0), ("o", "u"))])
        d["passages"] = [{"rooms": ["o", "p"], "line": [[20.5, -10], [20.5, -4]]}]
        return d
    held = solid(read(layout()).stories["L1"])
    assert held is not None and held.exact and not held.behind
    spaces = _parts(layout())[1]
    for rid in ("o", "p"):
        assert "space_exit_count" not in spaces[rid]["measures"], rid
        assert _outcome(_rule("space_exit_count >= 1"), spaces[rid]) == "needs_review"
    assert spaces["p"]["not_measured"]["space_exit_count"].startswith("p reaches no exit among the rooms read")


def test_a_door_onto_an_enclosed_space_read_on_another_level_is_refused():
    # review round 1 of #498: office a has a door into S, an enclosed space with no room given on level L2. Nothing
    # of S is one of this story's parts left out, so nothing of it was checked (it may be crossed, a vestibule, a
    # room whose egress runs through a): nothing measured, as before
    desc = _corridor(unread=False, extra_doors=[door("aS", (5, -0.25), (1, 0), ("a", "S"))])
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    desc["unknown_spaces"] = [{"id": "S", "name": "An enclosed area on Level 2 has no Room (40 sq ft)", "level": "L2"}]
    floor = read(desc).stories["L1"]
    assert "aS" in floor.closed and floor.stops
    assert solid(floor) is None
    a = _parts(desc)[1]["a"]
    assert "space_common_path" not in a["measures"] and "bounds" not in a
    # review round 2 of #498: with u not read too (so a part IS left out), the door onto S is what refuses it
    desc = _corridor(unread=True, extra_doors=[door("aS", (5, -0.25), (1, 0), ("a", "S"))])
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    desc["unknown_spaces"] = [{"id": "S", "name": "An enclosed area on Level 2 has no Room (40 sq ft)", "level": "L2"}]
    floor = read(desc).stories["L1"]
    assert "u" in floor.left_out and "aS" in floor.closed
    assert solid(floor) is None
    a = _parts(desc)[1]["a"]
    for m in ("space_common_path", "space_exit_count"):
        assert m not in a["measures"], m
    assert "bounds" not in a


def test_a_closet_left_out_off_rooms_someone_occupies_is_measured_round_beside_a_stair():
    # the live eval of #498 (case B, the twelve-unit's CLOSET 101-4): a closet left out, whose group (through the
    # corridor) holds offices, is no vestibule, so a stair off the corridor no longer refuses the whole story
    desc = _corridor(u_marks={"use": "closet", "lockable": False},
                     extra_rooms=[room("s", rect(31.5, 0, 41, 10), use="other", lockable=True)],
                     extra_doors=[door("cs", (36, 10.25), (1, 0), ("c", "s"), exit_id="s", kind="exit_enclosure")])
    held = solid(read(desc).stories["L1"])
    assert held is not None and held.exact
    story, spaces, _ = _parts(desc)
    assert SOLID in story["more"]
    # (the stair isn't traced to a door out in this layout, so a's figures wait on that, read whole or not)
    read_whole = _corridor(u_marks={"use": "closet", "lockable": False}, unread=False,
                           extra_rooms=[room("s", rect(31.5, 0, 41, 10), use="other", lockable=True)],
                           extra_doors=[door("cs", (36, 10.25), (1, 0), ("c", "s"), exit_id="s",
                                             kind="exit_enclosure")])
    assert spaces["a"]["not_measured"]["space_common_path"] ==         READ_ONLY + _parts(read_whole)[1]["a"]["not_measured"]["space_common_path"]


def test_a_room_whose_way_out_is_through_the_room_left_out_never_says_it_has_no_route():
    # the live eval of #498 (case C, the twelve-unit's LIVING 101-5 left out): bedroom d opens only into u, which a
    # route may cross; the routes find no way out of d round u, and said "part of the floor has no route to the exit
    # door", which is false: its way out runs through u. Each such figure names u instead
    desc = _corridor(u_marks={"use": "other", "lockable": False, "pass_through": True},
                     extra_rooms=[room("d", rect(10.5, -14, 20.5, -0.5), use="other", lockable=False, sleeping=True),
                                  room("k", rect(21, -14, 31, -0.5), use="closet")],
                     extra_doors=[door("du", (15, -0.25), (1, 0), ("d", "u")),
                                  door("kd", (20.75, -7), (0, 1), ("k", "d"))])
    _, spaces, _ = _parts(desc)
    for rid in ("d", "k"):
        p = spaces[rid]
        for m in ("space_common_path", "space_exit_count"):
            assert m not in p["measures"], (rid, m)
            why = p["not_measured"].get(m) or ""
            assert "no route" not in why and "u" in why and "which isn't read" in why, (rid, m, why)
    assert spaces["d"]["not_measured"]["space_common_path"].startswith("d has a door onto u")


def test_a_reason_about_rooms_read_alone_is_never_put_on_the_room_left_out():
    # review round 4 of #498: office a reaches exit B, and has a door into d, an office that can be locked. Its
    # egress-through-other-rooms reason is about d ("ad of a opens into d"), read whole or round u alike: never "a
    # reaches no exit ... by way of u", on an exact story (u can't be crossed) or a ceiling one (its bounds say why)
    def layout(marks, unread):
        desc = _corridor(u_marks=marks, unread=unread,
                         extra_rooms=[room("d", rect(0, -14, 10, -0.5), use="other", lockable=True)],
                         extra_doors=[door("ad", (5, -0.25), (1, 0), ("a", "d"))])
        for r in desc["rooms"]:
            if r["id"] in ("a", "b"):
                r["function"] = "business"
        return desc
    m = "space_egress_through_locked_room"
    whole = _parts(layout(None, False))[1]["a"]["not_measured"][m]
    assert whole.startswith("ad of a opens into d")
    # round 5: the routes' own reason, after a prefix always true of what was measured, naming u
    a = _parts(layout(None, True))[1]["a"]
    assert a["not_measured"][m] == READ_ONLY + whole
    a = _parts(layout({"use": "corridor", "lockable": False}, True))[1]["a"]
    assert "may cross u" in a["bounds"]["space_common_path"]["why"]
    assert a["not_measured"][m].startswith(READ_ONLY) and "reaches no exit" not in a["not_measured"][m]


def test_a_room_two_rooms_from_the_part_says_its_reason_was_measured_on_the_rooms_read_only():
    # review round 5 of #498: x (its own door onto the corridor) has a door into d, whose only way out is through g,
    # a corridor left out (a route may cross it). Round g, no route leaves d, and x's reason says so; true of what was
    # measured, not of the building: said after "measured on the rooms read only", naming g
    desc = _corridor(unread=False,
                     extra_rooms=[room("x", rect(40, 14.5, 50, 24), use="other", lockable=False, function="business"),
                                  room("d", rect(40, 24.5, 50, 34), use="other", lockable=False),
                                  room("g", rect(50.5, 14.5, 60, 34), use="corridor", lockable=False)],
                     extra_doors=[door("xc", (45, 14.25), (1, 0), ("x", "c")),
                                  door("xd", (45, 24.25), (1, 0), ("x", "d")),
                                  door("dg", (50.25, 29), (0, 1), ("d", "g")),
                                  door("gc", (55, 14.25), (1, 0), ("g", "c"))])
    [g] = [r for r in desc["rooms"] if r["id"] == "g"]
    del g["obstructions"]
    held = solid(read(desc).stories["L1"])
    assert held is not None and not held.exact
    x = _parts(desc)[1]["x"]
    refused = [w for k, w in x["not_measured"].items() if k.startswith("space_egress_through")]
    assert refused and all(w.startswith("measured on the rooms read only (g isn't read): ") for w in refused), refused


def test_an_exit_beyond_a_part_that_may_be_crossed_says_it_was_measured_on_the_rooms_read_only():
    # review round 5 of #498: a third exit X lies beyond u (a room a route may cross, left out), through corridor e.
    # Round u, the routes found X from office a "only through u, a room no route crosses": true of what was measured
    # (u solid), not of u. Said after "measured on the rooms read only (u isn't read)"
    desc = _corridor(u_marks={"use": "other", "lockable": False, "pass_through": True},
                     extra_rooms=[room("e", rect(10.5, -14, 20.5, -0.5), use="corridor")],
                     extra_doors=[door("ue", (15, -0.25), (1, 0), ("u", "e")),
                                  door("eX", (15, -14.25), (1, 0), ("e", "outside"), exit_id="X")])
    for r in desc["rooms"]:
        if r["id"] == "a":
            r["function"] = "business"
    a = _parts(desc)[1]["a"]
    said = a["not_measured"]["space_egress_through_other_room"]
    assert said.startswith(READ_ONLY + "an exit is reached from a's way out only through u"), said
