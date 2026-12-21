"""A small model to test on: rooms as RoomRead.cs reads them."""
from documentation_steps import stage1, tables


def room(name="Office", number=None, use=None, area=200.0, **more):
    room.n = getattr(room, "n", 0) + 1
    label = tables.uses()[use].label if use else None
    return {"id": f"r{room.n}", "name": name, "number": number or str(100 + room.n), "level": "L1", "state": "placed", "area_sf": area,
            "use": label, "facts": None, "group": None, **more}


def read(*rooms, facts=None, groups=None, units=None, spaces=(), not_rooms=None):
    return {"format": "gordium_docs_read/1", "project": "Test", "phase": "New Construction",
            "levels": [{"id": "L1", "name": "Level 1", "elevation_ft": 0}, {"id": "L2", "name": "Level 2", "elevation_ft": 10}],
            "rooms": list(rooms), "empty_areas": None if spaces is None else list(spaces), "unread_levels": [],
            "building": {"groups": groups, "facts": facts, "dwelling_units": units, "not_rooms": not_rooms}}


def items(rd, step):
    return [i for i in stage1.check(rd)["view"]["items"] if i["step"] == step]


def one(r, *others, facts=None, **kw):
    """The step 02 item of a room, beside others."""
    return next(i for i in items(read(r, *others, facts=facts, **kw), 2) if i.get("room") == r["id"])


def asked(i):
    return i["asks"][0].get("field") or i["asks"][0]["kind"] if i["asks"] else None
