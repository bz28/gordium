"""Small floors to test Step 06 on, as ExitPlanRead.cs reads them: rooms' outlines, doors, fixed things. Feet."""
from steps_model import read, room


def rect(x0, y0, x1, y1):
    return [[x0, y0], [x1, y0], [x1, y1], [x0, y1]]


def geo(r, *loops, **more):
    return {"id": r["id"], "loops": [list(l) for l in loops], "curved": False, "open": [], **more}


def door(did, at, a, b, width=3.0, wall=0.5):
    return {"id": did, "name": f"Door {did}", "at": list(at), "width_ft": width, "wall_ft": wall,
            "rooms": [a["id"] if a else None, b["id"] if b else None]}


def office(name="Office", people=2, group="B", **more):
    """An office of that many people: Table 1004.5 gives business areas 150 gross sq ft a person."""
    return room(name, use="office", area=150.0 * people, group=group, **more)


def corridor(name="Corridor"):
    return room(name, use="corridor", area=480.0, group="none")


def said(plan, *doors):
    """The saved text for these doors ticked as leading to an exit, each where it stands."""
    at = {d["id"]: d["at"] for d in plan["doors"]}
    return "@ways: out=" + " ".join(f"{d}@{at[d][0]:.2f}/{at[d][1]:.2f}" for d in sorted(doors))


def on_a_corridor(r=None, sprinklers="NFPA 13", extra_rooms=(), extra_geo=(), extra_doors=(), fixed=(), room_loops=None, facts_more=None, ways=("w", "e"), **kw):
    """The route note's test 4 (docs/decisions/2026-11-20_route_measurement.md): a room 20 ft by 15 ft, its one 3-ft door
    in the middle of its north wall, on a corridor 8 ft wide that runs 20 ft past it to the west and 20 ft to the east,
    with a door out at each end. Walls 6 in thick."""
    r = r or office()
    c = corridor()
    plan = {"level": "L1",
            "rooms": [geo(r, *(room_loops or [rect(0, 0, 20, 15)])), geo(c, rect(-20, 15.5, 40, 23.5)), *extra_geo],
            "doors": [door("d", (10, 15.25), r, c), door("w", (-20.25, 19.5), c, None), door("e", (40.25, 19.5), c, None), *extra_doors],
            "fixed": list(fixed)}
    rd = read(r, c, *extra_rooms, facts="; ".join(filter(None, [f"sprinkler_system={sprinklers}" if sprinklers else None, facts_more])) or None, **kw)
    rd["levels"] = rd["levels"][:1]
    rd["floors"] = [plan]
    rd["groups_elsewhere"] = []
    if ways:                               # the architect has said the two end doors lead to exits (nothing is known beyond them)
        rd["building"]["exit_limits"] = said(plan, *ways)
    return rd, r, c
