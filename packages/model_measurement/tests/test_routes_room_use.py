"""A room's use read from its function (model_measurement/routes/room_use.py): where the architect marked Gordium:
Function and not Gordium: Use, Gordium reads one, only where the function settles it, never making a room crossable,
and never a figure kinder than the room's real use could make it."""

import itertools
import re
import sys
from pathlib import Path

import pytest
import yaml

from model_measurement.routes import UNITS_FACT, measure, room_use
from model_measurement.routes.floor import USES, read
from model_measurement.routes.stops import STOPS
from model_measurement.routes.work_area import UNMARKED

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402

REPO = Path(__file__).resolve().parents[3]
MARKS = REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs"
TABLE = REPO / ("regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/records/"
                "occupant_load_factors.yaml")
ROOM_USE_KEYS = {"corridor_use_read", "use_function_differ", "units_use_read", "door_side_use_read",
                 "door_sides_no_use", "area_use_read_mechanical", "pass_through_function_differ"}
OUTDOOR = {"porch", "balcony", "deck", "terrace"}
FUNCTIONS = sorted(yaml.safe_load(TABLE.read_text(encoding="utf-8"))["functions"]) + sorted(OUTDOOR) + ["vestibule"]
END_ONLY_READ = ("commercial_kitchen", "accessory_storage_mechanical", "storage_stock_shipping")


def _marks_table(cls: str) -> dict:
    """{id: word} of a WordTable in Marks.cs (`public static class <cls>` ... `new(("Word", "id"), ...)`)."""
    text = MARKS.read_text(encoding="utf-8")
    body = text[text.index(f"public static class {cls}"):]
    body = body[:body.index(");")]
    return {i: w for w, i in re.findall(r'\("([^"]+)",\s*"([a-z0-9_]+)"\)', body)}


def test_every_function_gordium_function_takes_reads_a_use_or_none_on_purpose():
    """Each of Gordium: Function's words is either read (READ_AS) or never (NEVER_READ), none both: a new row of the
    table can't slip in read or unread by accident. Each read use is one of the route code's uses, never one no
    function names (corridor, lobby, closet, toilet, workroom)."""
    assert set(room_use.READ_AS) | room_use.NEVER_READ == set(FUNCTIONS)
    assert not set(room_use.READ_AS) & room_use.NEVER_READ
    assert set(room_use.READ_AS.values()) == {"kitchen", "accessory_storage", "day_care", "other"}
    assert set(room_use.READ_AS.values()) <= set(USES)
    assert {"warehouse", "library_stack", "parking_garage", "vestibule"} | OUTDOOR <= room_use.NEVER_READ


def test_the_words_are_the_marks_own():
    """The use and function words a reading says are Revit's dropdown words (Marks.cs), never Gordium's own."""
    assert room_use.USE_WORDS == _marks_table("RoomUses")
    functions = _marks_table("RoomFunctions")
    assert room_use.FUNCTION_WORDS == {f: functions[f] for f in room_use.READ_AS}
    # and every other word it takes, so no reason says an id (#596's review round 5)
    assert room_use.NEVER_READ_WORDS == {f: functions[f] for f in room_use.NEVER_READ}
    assert all(room_use.function_words(f) == functions[f] for f in FUNCTIONS)


@pytest.mark.parametrize("item, want", [
    ({"function": "commercial_kitchen"}, "kitchen"),
    ({"function": " Commercial_Kitchen "}, "kitchen"),                 # as floor.py keeps a function
    ({"function": "accessory_storage_mechanical"}, "accessory_storage"),
    ({"function": "storage_stock_shipping"}, "accessory_storage"),
    ({"function": "day_care"}, "day_care"),
    ({"function": "business"}, "other"),
    ({"function": "assembly_unconcentrated"}, "other"),
    ({"function": "business", "use": "workroom"}, None),               # a stated use always wins
    ({"function": "business", "pass_through": True}, None),            # read Other it could be crossed: never read
    ({"function": "commercial_kitchen", "pass_through": True}, None),
    ({"function": "warehouse"}, None),
    ({"function": "vestibule"}, None),
    ({"function": "porch"}, None),
    ({"function": "a typo"}, None),
    ({}, None),
])
def test_a_use_is_read_only_where_the_function_settles_it(item, want):
    assert room_use.read_use(item) == want


def _one_room(r):
    """The room `r` off a corridor whose exit is west, its door into the corridor."""
    c = room("c", rect(0, 15.5, 30, 23.5))
    return description([r, c], [door("d", (10, 15.25), (1, 0), ("r", "c")),
                                door("x", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="A")])


def _crossable(r) -> bool:
    story = read(_one_room(r)).stories["L1"]
    got = story.rooms.get("r")
    return got is not None and got.crossable


@pytest.mark.parametrize("function", FUNCTIONS + [None])
def test_no_reading_ever_turns_a_room_crossable(function):
    """The coordinator's pin, over every Function x Pass through x Can be locked (left out, Yes, No): a room with no
    use marked is never crossed, whatever its function reads; and a room given the use read from its function as if
    stated is never crossed either (a room with Pass through Yes is never read, and nothing else crosses a room of a
    read use: Other and Day care need Pass through Yes, Kitchen and Accessory storage never). A kitchen or storage
    Function never lets a route through."""
    for through, lockable in itertools.product((None, True, False), repeat=2):
        r = room("r", rect(0, 0, 20, 15), use=None, lockable=lockable, pass_through=through)
        if function is not None:
            r["function"] = function
        assert not _crossable(r), (function, through, lockable)
        got = room_use.read_use(r)
        if got is not None:
            assert not _crossable({**r, "use": got}), (function, through, lockable, got)
        if function in END_ONLY_READ:
            assert got in (None, "kitchen", "accessory_storage")
            assert got is not None or through is True


def test_a_door_into_a_room_read_from_its_function_waits_on_the_mark():
    """A use read from a function never rules a corridor out (a gross factor takes in the halls): the door's side is
    not known, its reason naming the reading and the mark, the room named for the card; stated, it is settled."""
    r = room("r", rect(0, 0, 20, 15), use=None, lockable=True, function="commercial_kitchen")
    d = {p["id"]: p for p in measure(_one_room(r))["parts"]["means_of_egress_door"]}["d"]
    assert d["measures"]["moe_door_to_corridor"] is True                       # its other side is the corridor
    r2 = room("r", rect(0, 0, 20, 15), use=None, lockable=True, function="commercial_kitchen")
    desc = _one_room(r2)
    desc["doors"][0]["sides"] = ["r", "outside"]
    desc["doors"][0]["plan"]["centre"] = [-0.25, 7.5]
    desc["doors"][0]["plan"]["along"] = [0, 1]
    d = {p["id"]: p for p in measure(desc)["parts"]["means_of_egress_door"]}["d"]
    assert "moe_door_to_corridor" not in d["measures"]
    assert d["not_measured"]["moe_door_to_corridor"] == STOPS["door_side_use_read"].format(
        name="d", room="r", reading=room_use.reading(r2))
    assert room_use.MARK_USE in d["not_measured"]["moe_door_to_corridor"]
    assert "Use: Kitchen, from its Function: Commercial kitchen" in d["not_measured"]["moe_door_to_corridor"]
    assert d["more"]["moe_door_to_corridor"] == {UNMARKED: ["r"]}
    desc["rooms"][0]["use"] = "kitchen"                                          # marked: settled
    d = {p["id"]: p for p in measure(desc)["parts"]["means_of_egress_door"]}["d"]
    assert d["measures"]["moe_door_to_corridor"] is False


def test_a_room_read_from_its_function_may_still_be_a_corridor():
    r = room("r", rect(0, 0, 20, 15), use=None, lockable=True, function="business")
    corridors = {p["id"]: p for p in measure(_one_room(r))["parts"]["corridor"]}
    assert corridors["r (as a corridor)"]["maybe"] == STOPS["corridor_use_read"].format(
        name="r", reading=room_use.reading(r))
    assert "has no use given" not in corridors["r (as a corridor)"]["maybe"]
    r["function"] = None                                                         # no function: as before
    corridors = {p["id"]: p for p in measure(_one_room(r))["parts"]["corridor"]}
    assert corridors["r (as a corridor)"]["maybe"] == STOPS["area_no_use"].format(name="r")


def test_the_dwelling_units_wait_on_the_mark_of_a_room_read_from_its_function():
    """A use read from a function never rules out a lobby shared between dwelling units: the count waits on the
    mark, its reason naming the reading, the rooms named for the card. A room with no use and no reading speaks
    first (its own reason, as before)."""
    from test_routes_dwelling_units import layout
    desc = layout([("residential", 1, 1), ("residential", 1, 1), ("business", 1, 1)], (False, False))
    desc["rooms"][0].update(use=None, pass_through=False, function="residential")   # (Pass through Yes: never read)
    story = measure(desc)["parts"]["story"][0]
    c = desc["rooms"][0]
    assert story["not_measured"][UNITS_FACT] == STOPS["units_use_read"].format(name=c["name"],
                                                                                 reading=room_use.reading(c))
    assert story["more"][UNITS_FACT] == {UNMARKED: [c["id"]]}
    desc["rooms"][0]["function"] = None
    story = measure(desc)["parts"]["story"][0]
    assert story["not_measured"][UNITS_FACT] == STOPS["units_use_unknown"].format(name=c["name"])


def _storage_story():
    """The straight-areas storage story, of a day care (Group I-4 stated: its main occupancy, so the storage rooms are
    its accessory occupancies, GOD-129; no covered area without walls stated, #596's review F2)."""
    from test_routes_straight_areas import storage_story
    return {**storage_story(), "building": {"occupancy_groups": ["I-4"], "unwalled_covered_areas": False}}


def test_the_areas_count_a_room_by_its_reading_and_say_it():
    """The storage room's use left out, its function Storage, stock or shipping area: the story's storage area counts
    it (490 sf inside its walls, as stated) and says the reading beside every row reading it; a day care room read Day
    care from its function counts in the day care area (4475 sf), one read Other from a business function doesn't
    (3975 sf)."""
    desc = _storage_story()
    desc["rooms"][0].update(use=None, function="storage_stock_shipping")
    story = measure(desc)["parts"]["story"][0]
    inside = [r["value"] for r in story["readings"]["story_accessory_area"] if r["named"]["accessory_area_face"]
              == "inside"]
    assert inside == [pytest.approx(490.0)]
    assert "storage area" not in story["confirm"]["story_accessory_area"]        # the reading, in the marks' words
    assert "s, Use: Accessory storage, from its Function: Storage, stock or shipping area" in \
        story["confirm"]["story_accessory_area"]
    assert room_use.MARK_USE in story["confirm"]["story_accessory_area"]
    assert story["measures"]["story_day_care_net_area"] == pytest.approx(4475.0)
    desc["rooms"][2].update(use=None, function="day_care")
    story = measure(desc)["parts"]["story"][0]
    assert story["measures"]["story_day_care_net_area"] == pytest.approx(4475.0)
    assert "d2, Use: Day care" in story["confirm"]["story_day_care_net_area"]
    desc["rooms"][2].update(function="business")
    story = measure(desc)["parts"]["story"][0]
    assert story["measures"]["story_day_care_net_area"] == pytest.approx(3975.0)
    assert "d2, Use: Other, from its Function: Business area" in story["confirm"]["story_day_care_net_area"]
    desc["rooms"][2].update(function=None)                                       # no reading: as before
    story = measure(desc)["parts"]["story"][0]
    assert story["not_measured"]["story_day_care_net_area"] == STOPS["area_no_use"].format(name="d2")


def test_a_stated_use_its_function_disagrees_with_is_a_persons_check():
    """A stated use always wins, and a function that really contradicts it is said (a needs-review line of the
    interior drawing), never settled in silence: Other, Corridor or Lobby (or a day care) beside a kitchen's or a
    storeroom's function (1016.2 item 6 bars egress through that room), and any day care mismatch. An end-only use
    beside a gross-area function (Kitchen or Closet beside Business area, Closet beside Accessory storage or mechanical
    equipment room: Table 1004.5's gross factors take those rooms in) agrees: the cold review's finding 1 (2026-12-02),
    a closet so marked once kept the egress answer from ever complying."""
    def problems(use, function):
        r = room("r", rect(0, 0, 20, 15), use=use, lockable=True, function=function)
        return [p for p in measure(_one_room(r))["problems"] if "Gordium: Use" in p]
    assert problems("other", "commercial_kitchen") == [STOPS["use_function_differ"].format(
        name="r", use="Other", function="Commercial kitchen", read="Kitchen")]
    assert problems("day_care", "business") == [STOPS["use_function_differ"].format(
        name="r", use="Day care", function="Business area", read="Other")]
    # each function's uses that disagree, written out by hand (round 2 of the cold review: never differ's own formula)
    crossed = {"other", "corridor", "lobby", "day_care"}
    disagree = {
        "commercial_kitchen": crossed,
        "storage_stock_shipping": crossed,
        "accessory_storage_mechanical": {"corridor", "lobby", "day_care"},   # Other: a mechanical room (round 2)
        "day_care": set(USES) - {"day_care"},
        "business": {"day_care"}, "mercantile": {"day_care"}, "residential": {"day_care"},
        "assembly_unconcentrated": {"day_care"}, "classroom": {"day_care"}, "outpatient": {"day_care"},
    }
    for function, want in disagree.items():
        for use in USES:
            said = room_use.differ({"id": "r", "name": "r", "use": use, "function": function})
            assert bool(said) == (use in want), (use, function)
    assert {f for f, u in room_use.READ_AS.items() if u == "other"} >= {"business", "mercantile", "residential",
                                                                        "assembly_unconcentrated", "classroom"}
    for function in (f for f, u in room_use.READ_AS.items() if u == "other"):    # every other occupied function too
        assert [u for u in USES if room_use.differ({"use": u, "function": function, "name": "r"})] == ["day_care"],             function
    for use, function in (("closet", "accessory_storage_mechanical"), ("kitchen", "business"), ("toilet", "mercantile"),
                          ("other", "warehouse"), ("kitchen", None), (None, "business")):
        assert problems(use, function) == [], (use, function)

def test_the_list_a_host_confirms_is_exactly_the_rooms_read_and_confirming_it_leaves_none():
    """The coordinator's item 5: what the pane's "Confirm the readings" shows and writes (room_use.listed) is exactly
    the rooms whose use is read, over every Function x Pass through x stated Use: never a room with a stated use, Pass
    through Yes or a function no use is read from. Each entry's use word is Gordium: Use's own (Revit writes it as
    shown), naming the use read; written into the rooms as stated uses, nothing is left to confirm and nothing else
    changes."""
    words = {w: u for u, w in room_use.USE_WORDS.items()}
    rooms = []
    for n, (function, through, use) in enumerate(itertools.product(FUNCTIONS + [None], (None, True, False),
                                                                  (None, "other", "kitchen"))):
        r = room(f"r{n}", rect(0, 0, 1, 1), use=use, pass_through=through, name=f"Room {n}")
        if function is not None:
            r["function"] = function
        rooms.append(r)
    got = room_use.listed({"rooms": rooms})
    assert [e["id"] for e in got] == [r["id"] for r in rooms if room_use.read_use(r)]
    assert got and all(set(e) == {"id", "name", "use", "function"} for e in got)
    by_id = {r["id"]: r for r in rooms}
    for e in got:
        r = by_id[e["id"]]
        assert r.get("use") is None and r.get("pass_through") is not True and r["function"] in room_use.READ_AS
        assert words[e["use"]] == room_use.read_use(r) and e["function"] == room_use.FUNCTION_WORDS[r["function"]]
        assert e["name"] == r["name"]
    confirmed = [dict(r, use=words[e["use"]]) if (e := next((x for x in got if x["id"] == r["id"]), None)) else r
                 for r in rooms]
    assert room_use.listed({"rooms": confirmed}) == []
    assert [r for r, c in zip(rooms, confirmed) if r != c] == [by_id[e["id"]] for e in got]
    assert room_use.listed({"rooms": "not a list"}) == [] and room_use.listed(None) == []


def test_a_room_that_may_be_a_mechanical_room_holds_the_storage_area_until_its_use_is_marked():
    """The cold review's finding 4 (2026-12-02): Accessory storage or mechanical equipment room is one row of Table
    1004.5 for both. Read Accessory storage (end-only, as both are), the room never counts in the story's storage area
    on the reading: counted, 508.2.3 could fail on a furnace room; left out, it could pass on a storeroom. The area
    waits on its Gordium: Use, the reason naming it and the card the room; marked, it counts as stated. The day care
    area doesn't turn on it (a storeroom and a mechanical room are both no day care)."""
    desc = _storage_story()
    desc["rooms"][0].update(use=None, function="accessory_storage_mechanical")
    story = measure(desc)["parts"]["story"][0]
    assert "story_accessory_area" not in (story.get("readings") or {})
    assert story["not_measured"]["story_accessory_area"] == STOPS["area_use_read_mechanical"].format(
        name="s", reading=room_use.reading(desc["rooms"][0]))
    assert room_use.MARK_USE in story["not_measured"]["story_accessory_area"]
    assert story["more"]["story_accessory_area"] == {UNMARKED: ["s"]}
    assert story["measures"]["story_day_care_net_area"] == pytest.approx(4475.0)
    desc["rooms"][0]["use"] = "accessory_storage"                               # marked: counted as stated
    story = measure(desc)["parts"]["story"][0]
    assert [r["value"] for r in story["readings"]["story_accessory_area"]
            if r["named"]["accessory_area_face"] == "inside"] == [pytest.approx(490.0)]
    assert "story_accessory_area" not in (story.get("confirm") or {})


def test_a_door_between_two_rooms_with_no_use_marked_names_both():
    """The cold review's finding 5 (2026-12-02): a door between a room whose use is read from its function and one
    with neither a use nor a function named only the first, its card only that room. Both are named, and the card
    asks Gordium: Use on both; two rooms with no reading say as before."""
    k = room("k", rect(0, 0, 20, 15), use=None, lockable=True, function="commercial_kitchen")
    x = room("x", rect(0, 15.5, 20, 30), use=None, lockable=True)
    desc = description([k, x], [door("d", (10, 15.25), (1, 0), ("k", "x")),
                                door("o", (-0.25, 7.5), (0, 1), ("k", "outside"), exit_id="A")])
    d = {p["id"]: p for p in measure(desc)["parts"]["means_of_egress_door"]}["d"]
    got = d["not_measured"]["moe_door_to_corridor"]
    assert got == STOPS["door_sides_no_use"].format(name="d", a="k", b="x",
                                                    each=f"k, {room_use.reading(k)}; x has no use given")
    assert room_use.MARK_USE in got and d["more"]["moe_door_to_corridor"] == {UNMARKED: ["k", "x"]}
    desc["rooms"][0]["function"] = None                                            # neither read: as before
    d = {p["id"]: p for p in measure(desc)["parts"]["means_of_egress_door"]}["d"]
    assert d["not_measured"]["moe_door_to_corridor"] == STOPS["door_side_no_use"].format(name="d", room="k")
    assert "moe_door_to_corridor" not in d["more"]


def test_a_mechanical_room_marked_workroom_or_other_agrees_with_its_row():
    """Round 2 of the cold review, finding 1: no word of Gordium: Use names a mechanical room, and Other beside
    Accessory storage or mechanical equipment room was said to disagree forever ("whose use is Accessory storage").
    Workroom (the word the confirm and the storage area's reason advise) and Other agree, and either, stated, counts
    the room out of the story's storage area (0 sf, measured, never held: round 3, finding 1); unmarked, the area waits
    on it. Other with Pass through Yes is said as the crossing it is (round 3, finding 2), never "the two disagree".
    On Europa's round 3 as Revit sent it, Furnace (30) so marked gives no problem."""
    import json
    assert room_use.differ({"name": "f", "use": room_use.MECHANICAL_USE, "function": room_use.MECHANICAL}) is None
    assert room_use.differ({"name": "f", "use": "other", "function": room_use.MECHANICAL}) is None
    said = room_use.differ({"name": "f", "use": "other", "function": room_use.MECHANICAL, "pass_through": True})
    assert said == STOPS["pass_through_function_differ"].format(name="f", function=room_use.FUNCTION_WORDS[
        room_use.MECHANICAL])
    assert "Pass through Yes" in said and "disagree" not in said
    said = room_use.differ({"name": "f", "use": "corridor", "function": room_use.MECHANICAL})
    assert "Workroom (a mechanical room)" in said                    # a corridor beside it: the row's two uses said
    assert "Workroom" in STOPS["area_use_read_mechanical"]
    for word in (room_use.MECHANICAL_USE, "other", None):
        desc = _storage_story()
        desc["rooms"][0].update(use=word, function=room_use.MECHANICAL)
        story = measure(desc)["parts"]["story"][0]
        held = (story["more"].get("story_accessory_area") or {}).get(UNMARKED)
        if word is None:
            assert held == ["s"] and "story_accessory_area" not in (story.get("readings") or {})
        elif word == "other":            # GOD-129 (orchestrator, 2026-12-21): for 508.2.3 Other may be a storeroom
            assert held is None and "story_accessory_area" not in (story.get("readings") or {}), word
            assert story["not_measured"]["story_accessory_area"] == STOPS["area_mechanical_maybe_storage"].format(
                name="s")
        else:
            assert held is None, word
            assert [r["value"] for r in story["readings"]["story_accessory_area"]] == [0.0, 0.0], word
    request = json.loads((REPO / "test_data/permit_models/365_connecticut/revit_request_round_3.json")
                         .read_text(encoding="utf-8"))
    from model_measurement.routes import outdoor
    for word in ("workroom", "other"):
        desc = json.loads(json.dumps(request["interior"]))
        furnace = next(r for r in desc["rooms"] if r.get("name") == "Furnace (30)")
        assert furnace["function"] == room_use.MECHANICAL and furnace.get("use") is None
        furnace["use"] = word
        got = measure(outdoor.indoors(desc)[0])
        assert not [p for p in got["problems"] if "Furnace (30)" in p], (word, got["problems"])


@pytest.mark.parametrize("fn", ["Commercial_Kitchen", " commercial_kitchen ", "DAY_CARE", "Residential", "Kitchenette",
                                "", 5, ["commercial_kitchen"], None])
def test_the_reading_reads_a_function_as_every_other_reader_does(fn):
    """Merge of train 9 into fix/room-fields-normalised: the use read from a function (room_use) and every other
    reader of a room's function (floor.function_of: occupant loads, the code choice, the routes) read one mark one
    way, so a variant spelling reads the use its listed word does, never "no reading" beside a function the floor
    reads; a mark that isn't text reads no use (the room waits on its Gordium: Use), never an error."""
    from model_measurement.routes.floor import function_of
    item = {"id": "r", "function": fn}
    want = function_of(item)
    assert room_use.function_of(item) == (want if isinstance(want, str) else None)
    assert room_use.read_use(item) == (room_use.READ_AS.get(want) if isinstance(want, str) else None)
