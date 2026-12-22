"""Step 07's word on Step 06's tick "each way leads to a different exit" (connect_rooms.tick, wired in stage1.check):
False takes the tick's pass away, True is shown and makes it, and anything Step 07 can't say leaves the architect's tick
as it is. Step 07 untouched never blocks Step 06."""
import pytest
from documentation_steps import connect_rooms as cr, stage1
from exit_plans import door, geo, office, on_a_corridor, rect
from steps_model import room
from test_step6 import card, click, exits, people, stated  # noqa: F401 (people: the fixture that gives each room its drawn people)


def plan(w="exit=Yes; access=Public; to=outside", e="exit=Yes; access=Public; to=outside", stair=False, connect=True, tick=True, people=2):
    """The room on a corridor with a door out at each end (exit_plans.on_a_corridor), and Step 07's read of the same floor.
    `stair`: the east door opens into a stair, not onto nothing."""
    if stair:
        st = room("Stair", use="stair", area=80.0, group="none")
        rd, r, c = on_a_corridor(r=office(people=people), extra_rooms=[st], extra_geo=[geo(st, rect(40.5, 15.5, 50, 23.5))], ways=("w",))
        rd["floors"][0]["doors"][2] = door("e", (40.25, 19.5), c, st)
        e = e.replace("to=outside", f"to={st['id']}")
    else:
        rd, r, c = on_a_corridor()
    if connect:
        on = lambda text, id_: f"{text}; on={id_}" if text else None
        rd["connect"] = {"rooms": [{"id": r["id"], "at": [10.0, 7.0], "connect": None}, {"id": c["id"], "at": [10.0, 19.5], "connect": f"shared=Yes; on={c['id']}"}],
                         "doors": [{"id": d["id"], "level": "L1", "at": d["at"], "sides": d["rooms"], "mark": None,
                                    "connect": on({"d": "access=Public", "w": w, "e": e}[d["id"]], d["id"])} for d in rd["floors"][0]["doors"]],
                         "joins": []}
    if tick:
        click(rd, room=r["id"], key="confirmed", value=True)
    return rd, r


def test_step_07_untouched_or_unread_never_blocks_step_06s_tick():
    for kw in (dict(connect=False), dict(w=None, e=None), dict(w="access=Public", e="access=Public")):
        rd, r = plan(**kw)
        got = card(rd, r)
        assert (got["k"], got["traced"]) == ("pass", None), kw
        rd, r = plan(tick=False, **kw)
        assert card(rd, r)["k"] == "confirm" and "tick that each way" in card(rd, r)["why"], kw
    rd, r = plan()
    rd["connect"] = {"rooms": 5, "doors": "x", "joins": None}          # a read that isn't in its format: the tick stays
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("pass", None)


def test_two_doors_straight_outside_stay_the_architects_tick():
    rd, r = plan()
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("pass", None)
    rd, r = plan(tick=False)
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("confirm", None)


def test_ways_that_dont_lead_to_two_exits_take_the_ticks_pass_away():
    for e in ("exit=Yes; access=Can be locked; to=outside", "exit=Yes; access=Staff only; to=outside"):
        rd, r = plan(e=e)
        got = card(rd, r)
        assert (got["k"], got["filter"], got["traced"]) == ("confirm", "needs_input", False), e
        assert "Step 07" in got["why"] and "don't lead to two different exits" in got["why"]
        assert not exits(rd)["done"] and stage1.check(rd)["steps"]["6"] == {"done": False}


def test_two_different_exits_traced_are_shown_and_the_limits_still_decide():
    rd, r = plan(stair=True, tick=False)
    got = card(rd, r)
    assert (got["k"], got["traced"]) == ("pass", True) and "Gordium traced both ways in Step 07" in got["note"]
    rd, r = plan(stair=True, tick=False, e="access=Public")            # the stair door not confirmed as an exit in Step 07: not known
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("confirm", None)
    rd, r = plan(stair=True, tick=False, people=60)                    # 60 people: over the table's 49, whatever the ways lead to
    assert card(rd, r)["k"] != "pass" and card(rd, r)["filter"] != "pass"


def test_a_door_ticked_in_step_06_and_not_an_exit_in_step_07_is_needs_input_naming_the_door():
    rd, r = plan(e="exit=No; access=Public; to=outside")
    got = card(rd, r)
    assert (got["k"], got["filter"], got["traced"]) == ("confirm", "needs_input", None)
    assert got["why"].startswith("Door 3 is ticked in this step as leading to an exit, but in Step 07 it is answered \"not an exit\"")


def test_the_word_is_never_true_on_what_it_cant_match():
    rd, r = plan(stair=True, tick=False)
    assert cr.tick(None, r["id"], "c", ["w", "e"]) == (None, None)
    for ways in (["w"], ["w", "w"], ["w", "nope"], ["stair:nope", "w"], [3, None]):
        assert cr.tick(cr.Floor({"id": "L1", "name": "L1"}), r["id"], "c", ways) == (None, None)
