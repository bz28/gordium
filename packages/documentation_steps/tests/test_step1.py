from steps_model import items, read, room
from documentation_steps import finding, room_use, stage1, tables


def names(n):
    return room_use.from_name(n)


def by_id(rd, start):
    return [i for i in items(rd, 1) if i["id"].startswith(start)]


def test_a_plain_name_is_a_proposal_never_a_pass():
    i = by_id(read(room("Classroom")), "use:")[0]
    assert i["use"] == "classroom" and i["filter"] == "architect_review" and i["status"] == "needs_review"


def test_confirmed_passes_and_a_word_not_ours_doesnt():
    assert by_id(read(room("X", use="office")), "use:")[0]["filter"] == "pass"
    r = room("Office")
    r["use"] = "Offices and such"
    assert by_id(read(r), "use:")[0]["filter"] == "architect_review"


def test_the_last_words_name_the_room():
    assert names("Mercantile Storage") == ("storage",)
    assert names("Bedroom 1 Closet") == ("closet",)
    assert names("Stair Hall") == ("stair",)
    assert names("Chemical Storage") == ("hazard_storage",)


def test_two_readings_or_none_is_unclear():
    for n in ("Kitchen / Dining", "FUTURE", "Room", "Zorblax", "Office xyz", "", None, "12", "Accessible Suite - Not required"):
        p = room_use.propose({"name": n})
        assert p.use is None, n
        i = by_id(read(room(n)), "use:")[0]
        assert i["filter"] == "needs_input", n


def test_dining_is_a_homes_only_beside_a_home():
    assert room_use.propose({"name": "Dining"}, homes=False).use == "dining"
    assert room_use.propose({"name": "Dining"}, homes=True).use is None
    assert room_use.propose({"name": "Kitchen"}, homes=True, building_groups=["R-2"]).use == "dwelling_living"


def test_the_egress_marks_narrow_and_disagreeing_marks_are_unclear():
    assert room_use.propose({"name": "Kitchen", "function": "Commercial kitchen"}).use == "commercial_kitchen"
    assert room_use.propose({"name": "Office", "function": "Mercantile"}, homes=False).use is None
    assert room_use.propose({"name": "Space 4", "egress_use": "Corridor"}).use == "corridor"


def test_duplicate_numbers_are_one_task_naming_the_rooms():
    a, b = room("Office", "101"), room("Closet", " 101 ")
    got = by_id(read(a, b), "number:")
    assert len(got) == 1 and got[0]["filter"] == "needs_input" and got[0]["elements"] == [a["id"], b["id"]]


def test_no_number():
    r = room("Office")
    r["number"] = " "
    assert by_id(read(r), "number:")[0]["filter"] == "needs_input"


def test_rooms_not_enclosed_and_redundant_are_told_of_and_those_not_placed_are_not():
    got = by_id(read(room(state="not_placed"), room(state="not_enclosed", area=None), room(state="redundant", area=None)), "")
    assert {i["id"].split(":")[0] for i in got if i["filter"] == "needs_input"} >= {"state"}
    assert "not placed" not in str(got)
    assert len([i for i in got if i["id"].startswith("state:")]) == 2


def test_a_second_room_in_one_space_is_asked_to_go_not_to_be_used():
    a, b = room("Office", use="office"), room("Office", state="redundant", area=None)
    got = items(read(a, b), 1)
    assert [i["rule"] for i in got if b["id"] in i["elements"]] == ["room_placed"]
    assert not stage1.check(read(a, b))["steps"]["1"]["done"]
    assert [i["room"] for i in items(read(a, b), 2)] == [a["id"]]


def test_no_rooms_at_all_is_input_in_both_steps():
    for s in (1, 2):
        assert any(i["filter"] == "needs_input" for i in items(read(), s))
        assert not stage1.check(read())["steps"][str(s)]["done"]


def test_spaces_not_read_are_never_a_pass():
    got = by_id(read(room(use="office"), spaces=None), "spaces")
    assert got[0]["filter"] == "needs_input"


def space(n, area=100.0, at=(1.0, 2.0)):
    return {"id": f"area:L1:{n}", "level": "L1", "area_sf": area, "at": list(at) if at else None}


def test_spaces_with_no_room():
    got = by_id(read(room(use="office"), spaces=[space(1), space(2, 3), space(3, 4)]), "space")
    assert len(got) == 1 and got[0]["filter"] == "needs_input" and got[0]["name"] == "3 spaces with no room"
    assert [p["label"] for p in got[0]["parts"]] == ["100 sf", "2 under 10 sf"] and len(got[0]["spaces"]) == 3
    one = by_id(read(room(use="office"), spaces=[space(1)]), "space")[0]
    assert one["name"] == "Space with no room" and not one["parts"]


def test_a_level_lists_its_rooms_then_its_spaces():
    rd = read(room("Office", level="L2"), room("Office", level="L1"), spaces=[space(1), {**space(2), "level": "L2"}])
    got = [(i["rule"], i["level"]) for i in items(rd, 1) if i["rule"] != "room_number"]
    assert got == [("room_use", ["L1"]), ("space_has_room", ["L1"]), ("room_use", ["L2"]), ("space_has_room", ["L2"])]


def test_not_a_room_is_remembered_until_the_space_changes():
    said = "Level 1@1.0,2.0,100.0"
    assert by_id(read(room(use="office"), spaces=[space(1)], not_rooms=said), "spaces:all")
    assert by_id(read(room(use="office"), spaces=[space(1, 130)], not_rooms=said), "spaces:L1")
    assert by_id(read(room(use="office"), spaces=[space(1, 100, (9, 9))], not_rooms=said), "spaces:L1")


def test_a_question_asked_twice_counts_once():
    a, b = room("X", use="dwelling_sleeping"), room("Y", use="dwelling_living")
    got = finding.counts(items(read(a, b, facts="governing_code=Building Code"), 2))
    assert next(f for f in got if f["key"] == "needs_input")["count"] == 1


def test_labels_and_names_are_unique_enough():
    assert len(tables.by_label()) == len(tables.uses())


def test_a_level_with_no_rooms_is_one_question_never_dropped():
    up = [{**space(n), "level": "L2"} for n in (4, 5, 6)]
    got = by_id(read(room(use="office"), spaces=up), "spaces")
    assert [i["id"] for i in got] == ["spaces:bare"] and got[0]["rooms"] == ["Level 2"] and len(got[0]["spaces"]) == 3


def test_a_loop_of_no_size_is_not_a_space():
    assert by_id(read(room(use="office"), spaces=[space(1, 0.0, None)]), "spaces:all")
    assert not by_id(read(room(use="office"), spaces=[space(1, 80.0, None)]), "spaces:all")


def test_a_bedroom_keeps_kitchens_unclear_whatever_groups_are_stated():
    """A practice house model: groups stated with no R, and bedrooms in the model."""
    assert by_id(read(room("Kitchen"), room("Bedroom"), groups="A-3, B", facts="governing_code=Building Code"), "use:")[0]["filter"] == "needs_input"
    assert by_id(read(room("Kitchen"), groups="B"), "use:")[0]["use"] == "commercial_kitchen"


def test_names_found_in_the_snowdon_sample():
    assert names("Live/Work Unit") == names("Live/Work Loft Unit") == names("Live / Work Unit 3") == ("live_work",)
    assert names("Machine RM") == ("mechanical",) and names("Office Unit") == ("office",) and names("Café Kitchen") == ("commercial_kitchen",)
    assert names("Commercial/Retail") == ("retail",) and len(names("Green Roof")) == 2 and len(names("Commercial")) == 2


def test_names_found_in_the_advanced_sample():
    assert names("Vest.") == ("lobby",) and names("Advisors") == ("office",)
    for unclear in ("Computer Lab", "Instruction", "Photo Lab"):
        assert room_use.propose(room(unclear)).use is None, unclear


def test_two_words_offer_the_use_both_say_first():
    assert names("Kitchen & Dining")[0] == "dwelling_living" and len(names("Kitchen & Dining")) == 3
    assert names("Entry Hall") == ("lobby",)


def test_a_plain_support_name_stands_beside_a_looser_mark():
    """A later version of that house: stair halls marked Corridor, chases marked Closet, a laundry marked Residential."""
    assert room_use.propose(room("Stair Hall", egress_use="Corridor")).use == "stair"
    assert room_use.propose(room("Chase", egress_use="Closet")).use == "shaft"
    assert room_use.propose(room("Laundry", function="Residential")).use == "laundry"
    assert room_use.propose(room("Closet", egress_use="Kitchen")).use is None
    assert room_use.propose(room("Closet", function="Business area")).use is None


def test_many_repeated_numbers_are_one_task():
    few = by_id(read(*[room("Office", number=str(n // 2)) for n in range(6)]), "number")
    many = by_id(read(*[room("Office", number=str(n // 2)) for n in range(40)]), "number")
    assert len(few) == 3 and [i["id"] for i in many] == ["numbers:many"] and len(many[0]["rooms"]) == 40


def test_a_note_after_the_name_is_not_a_use():
    assert room_use.propose(room("CORRIDOR (UNLABELLED)")).use == "corridor"
    assert room_use.propose(room("Closet (typ.)")).use == "closet"
    assert room_use.propose(room("Corridor (painting)")).use is None
    assert room_use.propose(room("(UNLABELLED)")).use is None


def test_a_misspelt_name_is_offered_never_proposed():
    got = room_use.propose(room("Caferteria"))
    assert got.use is None and got.uses[0] == "dining"
    assert room_use.propose(room("Bandstand")).uses == ()


def test_rooms_only_in_another_phase_are_told_of():
    """The mock day care: its rooms are in Existing, the proposed building's phase has none."""
    rd = {**read(), "phase": "New Construction", "elsewhere": [{"phase": "Existing", "rooms": 25}]}
    for i in stage1.check(rd)["view"]["items"]:
        assert i["name"] == "No rooms in New Construction" and i["filter"] == "needs_input"
        assert i["asks"][0]["headline"] == "25 in Existing: place them in a plan of phase New Construction"
