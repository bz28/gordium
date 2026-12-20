"""Day care, kitchens and borrowed groups: what the second code check (2026-12-20) found could pass wrongly."""
import pytest
from steps_model import asked, items, one, read, room
from documentation_steps import room_use, stage1

O, Y, B, A = ("care_place=Another building; care_age=" + a for a in ("Children over 2½", "Children 2½ or younger", "Both ages of children", "Adults"))


def care(facts, group=None, **kw):
    return room("Care", use="day_care", facts=facts, group=group, area=800, **kw)


def say(i):
    return i["filter"], i.get("suggested")


@pytest.mark.parametrize("serves", ["E", "M", "R-2", "B", "A-2"])
def test_a_kitchen_needs_the_dining_it_serves(serves):
    k = room("K", use="commercial_kitchen", area=4000, facts=f"kitchen_serves=Yes; serves={serves}", group=serves)
    for others in ([room(use="office", group="B")], [], [room("??")], [room("C", use="classroom", facts="grades=Through 12th grade", group="E", area=900)]):
        assert one(k, *others)["filter"] != "pass"


def test_a_kitchen_of_a_school_cafeteria_cites_the_cafeterias_section():
    k = room("K", use="commercial_kitchen", facts="kitchen_serves=Yes", group="E")
    school = room("C", use="classroom", facts="grades=Through 12th grade", group="E", area=900)
    i = one(k, room("Caf", use="dining", area=3000, facts="accessory=Yes; serves=E", group="E"), school)
    assert i["filter"] == "pass" and i["code"]["section"] == "303.1.3"


def test_a_kitchen_doesnt_pass_on_a_cafeteria_whose_own_group_is_nowhere():
    k = room("K", use="commercial_kitchen", facts="kitchen_serves=Yes", group="E")
    caf = room("Caf", use="dining", area=3000, facts="accessory=Yes; serves=E", group="E")
    assert one(k, caf, room(use="office"))["filter"] != "pass"


def test_rooms_that_borrow_a_group_dont_lend_it():
    """A kitchen, or a small day care, said to serve E makes no E for the hall beside it."""
    for lender in (room("K", use="commercial_kitchen", facts="kitchen_serves=Yes; serves=E", group="E"), care(O + "; serves=E", "E")):
        said, auto = room("Hall", use="corridor", facts="serves=E", group="E"), room("Hall", use="corridor", group="E")
        for others in ([lender], [lender, care(A, "I-4")]):
            for i in items(read(said, auto, *others, facts="persons_in_care=5"), 2):
                assert i["filter"] != "pass" or i["approved"] == "I-4", i["name"]


def test_small_day_care_is_part_of_a_group_that_is_there():
    c = care(O + "; serves=B", "B")
    i = one(c, room(use="office"), facts="persons_in_care=5")
    assert i["filter"] == "pass" and i["code"]["section"] == "305.2.2"
    assert one(care(A + "; serves=B", "B"), room(use="office"), facts="persons_in_care=5")["code"]["section"] == "308.5.3"


def test_each_age_is_counted_by_itself():
    old, young = care(O, "E"), care(Y + "; care_exit=Yes", "E")
    assert asked(one(old, young, facts="persons_in_care=6")) == "children_older"
    f = "persons_in_care={}; children_older={}; children_young={}"
    for n, o, y, want in ((6, 3, 3, (0, 0)), (12, 6, 6, (1, 1)), (110, 90, 20, (1, 1)), (120, 5, 101, (0, 0)), (50, 5, 6, (0, 1))):
        got = [one(a, b, facts=f.format(n, o, y))["filter"] == "pass" for a, b in ((old, young), (young, old))]
        assert got == [bool(w) for w in want], (n, o, y)
    assert one(old, care(A, "I-4"), facts="persons_in_care=6; children_older=3")["filter"] != "pass"
    assert asked(one(old, young, facts=f.format(6, 5, 5))) == "children_older"          # more children than persons: asked again


def test_one_room_without_an_exit_door_loses_it_for_all():
    a, no, blank = care(Y + "; care_exit=Yes", "E"), care(Y + "; care_exit=No", "I-4"), care(Y)
    assert say(one(a, no, facts="persons_in_care=40")) == ("fail", ["I-4"])
    assert one(a, blank, facts="persons_in_care=40")["filter"] == "needs_input"
    assert one(a, room("??"), facts="persons_in_care=40")["filter"] == "needs_input"
    assert one(a, care(Y + "; care_exit=Yes"), facts="persons_in_care=40")["filter"] == "pass"


def test_a_room_of_both_ages_is_held_to_the_youngers_rule():
    f = "persons_in_care=40; children_young=10; children_older=30"
    assert say(one(care(B + "; care_exit=No"), facts=f)) == ("architect_review", ["I-4"])
    assert say(one(care(B + "; care_exit=Yes"), facts=f)) == ("architect_review", ["E"])


def test_a_weekday_day_care_beside_a_nursery_during_services():
    nave = room("Nave", use="worship", area=3000, facts="accessory=No", group="A-3")
    during = room("Nursery", use="day_care", facts="care_place=A place of worship, during services; serves=A-3", group="A-3")
    week = care(Y + "; care_exit=No")
    assert one(during, nave, week, facts="persons_in_care=40")["filter"] == "pass"
    assert one(week, nave, during, facts="persons_in_care=40")["suggested"] == ["I-4"]
    assert one(during, facts="persons_in_care=40")["filter"] != "pass"


@pytest.mark.parametrize("name", ["Infant Classroom", "Toddler Classroom", "Nursery Classroom", "Preschool Classroom", "Daycare Classroom", "Sunday School Classroom", "Toddler Activity Room", "Daycare Activity Room"])
def test_a_classroom_named_for_infants_is_asked_about(name):
    got = room_use.propose({"name": name}, False)
    assert got.use is None and {"day_care", "religious_education"} & set(got.uses)


@pytest.mark.parametrize("name,use", [("Classroom", "classroom"), ("Mountain Classroom", "classroom"), ("Infant Storage", "storage"), ("Infant Room", "day_care"), ("Infant Sleeping", "day_care"), ("Staff Lounge", "common_room")])
def test_other_names_are_as_they_were(name, use):
    assert room_use.propose({"name": name}, False).use == use


def test_a_kitchens_older_answer_doesnt_hide_that_no_dining_stands():
    k = room("K", use="commercial_kitchen", area=3000, facts="kitchen_serves=Yes; serves=M", group="A-2")
    school = room("C", use="classroom", facts="grades=Through 12th grade", area=900)
    assert one(k, room("Caf", use="dining", area=3000, facts="accessory=Yes; serves=B", group="A-2"), school)["filter"] != "pass"
    assert one(k, room("Caf", use="dining", area=3000, facts="accessory=No", group="A-2"), school)["filter"] == "pass"
