"""Makes reads/exit_limits.json, the sample floor the pane's step 06 is drawn from (render.sh): a made-up restaurant
floor like the one on the step's design page. Run from the repo with documentation_steps and model_measurement on
PYTHONPATH:  python apps/revit_documentation/tools/pane_render/reads/make_exit_limits.py"""
import json
from pathlib import Path

from documentation_steps import stage1, tables


def rect(x0, y0, x1, y1):
    return [[x0, y0], [x1, y0], [x1, y1], [x0, y1]]


ROOMS = [  # id, name, number, use, group, outline
    ("dining", "Dining", "101", "dining", "A-2", rect(0, 0, 45.5, 29.5)),
    ("bar", "Bar", "102", "bar", "A-2", rect(51.5, 0, 66, 16.5)),
    ("kitchen", "Kitchen", "103", "commercial_kitchen", "A-2", rect(66.5, 0, 100, 29.5)),
    ("office", "Office", "104", "office", "B", rect(0, 38.5, 20, 52)),
    ("mech", "Mechanical", "105", "mechanical", "A-2", rect(20.5, 38.5, 40, 52)),
    ("store", "Storage", "106", "storage", "S-1", rect(40.5, 38.5, 60, 52)),
    ("women", "Women", "107", "toilet", "A-2", rect(60.5, 38.5, 70, 52)),
    ("main", "Corridor", "108", "corridor", "none", rect(0, 30, 100, 38)),
    ("side", "Side corridor", "109", "corridor", "none", rect(46, 0, 51, 29.5)),
    ("stair", "Stair 1", "110", "stair", "none", rect(100.5, 30, 110, 38)),
]
DOORS = [  # id, mark, where, the rooms it joins
    ("d1", "1", (10, 29.75), "dining", "main"), ("d2", "2", (36, 29.75), "dining", "main"), ("d3", "3", (51.25, 12), "bar", "side"),
    ("d4", "4", (48.5, 29.75), "side", "main"), ("d5", "5", (80, 29.75), "kitchen", "main"), ("d6", "6", (10, 38.25), "office", "main"),
    ("d7", "7", (30, 38.25), "mech", "main"), ("d8", "8", (65, 38.25), "women", "main"), ("d9", "9", (-0.25, 34), "main", None),
    ("d10", "10", (100.25, 34), "main", "stair"),
]


def area(o):
    return (o[2][0] - o[0][0]) * (o[2][1] - o[0][1])


read = {
    "format": "gordium_docs_read/1", "project": "Restaurant (sample)", "phase": "New Construction",
    "levels": [{"id": "L1", "name": "1st floor", "elevation_ft": 0, "floor_sf": 5900}],
    "rooms": [{"id": i, "name": name, "number": number, "level": "L1", "state": "placed", "area_sf": round(area(o), 1), "use": tables.uses()[use].label,
               "facts": "kitchen_serves=Yes" if i == "kitchen" else None, "group": group} for i, name, number, use, group, o in ROOMS],
    "empty_areas": [], "unread_levels": [], "groups_elsewhere": [],
    "building": {"groups": None, "facts": "sprinkler_system=NFPA 13; hazard_any=No", "dwelling_units": None, "not_rooms": None, "exit_limits": None},
    "floors": [{"level": "L1",
                "rooms": [{"id": i, "loops": [o], "curved": False, "open": []} for i, *_, o in ROOMS],
                "doors": [{"id": i, "name": f"Door {mark}", "at": list(at), "width_ft": 3.0, "wall_ft": 0.5, "rooms": [a, b]} for i, mark, at, a, b in DOORS],
                "fixed": [{"id": "counter", "name": "Bar counter", "outline": rect(55, 3, 57, 12)}]}],
}
read["building"]["exit_limits"] = "@ways: out=d9@-0.25/34.00"        # the architect has said the west door leads to an exit
cards = {c["room"]: c for c in stage1.check(read)["exits"]["rooms"]}
ok = lambda i: f"ok={cards[i]['stop'][0]:.2f} {cards[i]['stop'][1]:.2f}, to={cards[i]['to']}"
read["building"]["exit_limits"] = f"@ways: out=d9@-0.25/34.00; office: {ok('office')}; mech: un=1, {ok('mech')}"
Path(__file__).with_name("exit_limits.json").write_text(json.dumps(read, indent=1), encoding="utf-8", newline="\n")
for c in stage1.check(read)["exits"]["rooms"]:
    print(c["name"], "|", c["title"], "|", c["people"], c["used_ft"] and round(c["used_ft"], 1), "|", c["why"])
