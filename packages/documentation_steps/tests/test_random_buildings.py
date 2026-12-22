"""Random buildings, every answer at random: what passes is held to the code's conditions written again here, on their own."""
import random

from steps_model import read, room
from documentation_steps import stage1, tables

USES = ["day_care"] * 5 + ["commercial_kitchen"] * 3 + ["dining", "dining", "classroom", "office", "corridor", "corridor", "storage", "common_room", "retail", "worship", "dwelling_unit", None]
WORSHIP, HOME = "A place of worship, during services", "A dwelling unit"
TAKES = {"corridor", "commercial_kitchen", "day_care", "storage", "common_room"}


def building(rnd):
    say = lambda p, *a: rnd.choice(a) if rnd.random() < p else None
    rooms, facts = [], []
    for _ in range(rnd.randint(1, 6)):
        use, g = rnd.choice(USES), rnd.choice(["E", "E", "I-4", "B", "A-2", "A-3", "M", "R-2"])
        f = {"accessory": say(.6, "Yes", "No"), "serves": say(.6, "E", "B", "A-2", "A-3", "I-4", "M"), "hazard": None, "kitchen_serves": say(.9, "Yes", "No"), "grades": say(.9, "Through 12th grade", "Above 12th grade"),
             "care_place": say(.95, "Another building", "Another building", "Another building", WORSHIP, HOME), "care_exit": say(.9, "Yes", "Yes", "No"),
             "care_age": say(.95, "Children over 2½", "Children 2½ or younger", "Both ages of children", "Adults")}
        rooms.append((use, g, f, room("X", use=use, group=g, area=rnd.choice([90, 400, 800, 3000]), facts="; ".join(f"{k}={v}" for k, v in f.items() if v))))
    n, o, y = say(.95, 4, 5, 6, 40, 101, 130), say(.7, 0, 3, 5, 6, 40), say(.7, 0, 5, 6, 100, 101)
    given = {"persons_in_care": n, "children_older": o, "children_young": y, "hazard_any": "No", "governing_code": "Building Code"}
    return rooms, given


def hunt(seed, times):
    rnd, passed = random.Random(seed), 0
    for _ in range(times):
        rooms, given = building(rnd)
        answer = stage1.check(read(*(r[3] for r in rooms), facts="; ".join(f"{k}={v}" for k, v in given.items() if v is not None)))
        ok = {i["room"] for i in answer["view"]["items"] if i["step"] == 2 and i["filter"] == "pass"}
        gives = {i["room"]: i.get("suggested") or [] for i in answer["view"]["items"] if i["step"] == 2}       # the group due, whatever was approved
        n, o, y = (given[k] for k in ("persons_in_care", "children_older", "children_young"))
        care = [r for r in rooms if r[0] == "day_care" and r[2]["care_place"] != WORSHIP]
        ages = {r[2]["care_age"] for r in care}
        if None not in (n, o, y) and o + y > n or y is None and o is not None and n is not None and o > n or o is None and y is not None and n is not None and y > n:
            o = y = None
        if len(ages) == 1:
            o, y = (n if o is None and "Children over 2½" in ages else o), (n if y is None and "Children 2½ or younger" in ages else y)
        young = [r for r in care if r[2]["care_age"] in ("Children 2½ or younger", "Both ages of children")]
        everyone = all(r[0] for r in rooms)
        for use, g, f, r in rooms:
            if r["id"] not in ok:
                continue
            passed += 1
            why = (use, g, f, given, [x[:3] for x in rooms])
            if use == "day_care" and f["care_place"] == "Another building" and n > 5:
                if g == "E" and f["care_age"] == "Children over 2½":
                    assert o is not None and o > 5, why                                                       # 305.2
                elif g == "E":
                    assert f["care_age"] != "Adults" and everyone and None not in ages and y is not None and 5 < y <= 100 and all(x[2]["care_exit"] == "Yes" for x in young), why       # 308.5.1
                else:
                    assert g == "I-4", why
            if use == "commercial_kitchen" and f["kitchen_serves"] == "Yes":
                assert any(x[0] == "dining" and g in gives[x[3]["id"]] for x in rooms), why                                # 303.3
            if use in TAKES and g in ("E", "M", "A-2", "A-3") and not (use == "day_care" and g == "E" and n and n > 5) and not (use in ("storage", "common_room")):
                lends = {"E": {"classroom", "day_care"}, "M": {"retail"}, "A-2": {"dining"}, "A-3": {"worship", "common_room"}}[g]
                assert any(x[0] in lends and x[3] is not r for x in rooms), why                               # somebody else has it
    return passed


def test_nothing_passes_that_the_code_doesnt_give():
    assert hunt(1, 2500) > 200


if __name__ == "__main__":
    import sys
    print(hunt(int(sys.argv[1]), int(sys.argv[2])), "passes, none false")
