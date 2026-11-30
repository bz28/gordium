"""A row's asks only for what can change it (Ben's rule: ask the architect as few questions as possible; the Setup
form's own test, PR #328, for one row's cards): panel_data.unasked leaves a measure the row has no value for unasked
only where no answer to it, whatever the others are, changes the row's status, and never hides a question on a guess
(a number, too many settings, two that settle it together), and a row in review never loses its reason.

Every rule here is a copy of a real one (Maine's NFPA 101 16.2.5.2 dead end; New York's 1017.2 travel distance) with
its formulas changed where a test needs a shape: never the law."""

import copy
import itertools

import pytest

from design_checker import each_part, panel_data, present
from rule_format import parts
from rule_format.rulebook import REPO, Context, load

MAINE = REPO / "regulations/jurisdictions/maine/maine_state"
NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
DAY_CARE = {"nfpa_day_care_occupancy": True, "day_care_existing": False}


@pytest.fixture(scope="module")
def maine():
    rules = {r["id"]: r for r in load(MAINE / "5_building_code_rules/drafted/general.yaml")["rules"]}
    return rules["general.nfpa_16_2_5_2_dead_end"], Context.for_jurisdiction(MAINE).allowed()


@pytest.fixture(scope="module")
def new_york():
    rules = {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]}
    return rules["general.bc_1017_2_travel_distance"], Context.for_jurisdiction(NY).allowed()


def item_of(rule, given, values, allowed):
    got = each_part.check_parts([copy.deepcopy(rule)], given, values, allowed)
    (item,) = got["items"]
    return item


def corridor(length=30.0):
    return {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {"corridor_dead_end_length": length}}]}


def asked(item):
    return [c["measure"] for c in item.get("causes") or [] if c.get("measure")]


def can_change(rule, given, values, allowed):
    """The facts panel_data.unasked finds can change the row (asked now, or once the walk's are answered)."""
    (part,) = next(iter(given.values()))
    kind = rule["for_each"]
    own = set(parts.measure_kinds(kind))
    kinds = panel_data._kinds(allowed, parts.measure_kinds(kind))
    known = {**parts.building_values(values), **{m: (part.get("measures") or {}).get(m)
                                                 for m in parts.formula_names(rule) & own}}
    panel_data._WORKED.clear()
    return sorted(panel_data.unasked(rule, known, kinds, allowed, part, own)[2] or [])


def statuses(rule, given, values, allowed, facts):
    """The row's status at every setting of `facts` (yes/no), each blank or stated: {setting: status}."""
    out = {}
    for point in itertools.product((None, False, True), repeat=len(facts)):
        v = {**values, **{f: x for f, x in zip(facts, point) if x is not None}}
        (row,) = parts.rows(rule, given, v, allowed)
        out[point] = row["outcome"]
    return out


def test_a_story_asks_only_the_fact_that_can_change_it(new_york):
    """1017.2 on a story of a building whose groups aren't stated, its rooms possibly seating people (a review that
    then holds whatever else is stated): only "whether Group I-4" can change the row (it applies only to I-4), so
    it is the one fact asked; the sprinkler system, fixed seating, special spaces and the balcony increase, which
    no answer moves, aren't. Checked by brute force over every setting of all five, each blank or stated."""
    rule, allowed = new_york
    story = {"story": [{"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": 60.0,
                                                                    "story_assembly_seating_possible": True}}]}
    item = item_of(rule, story, {}, allowed)
    assert item["status"] == present.REVIEW
    assert asked(item) == ["occupancy_group_i4"], item["causes"]
    facts = ["occupancy_group_i4", "sprinklered_903_3_1_1", "assembly_fixed_seating", "special_egress_spaces",
             "egress_balcony_increase_taken"]
    got = statuses(rule, story, {}, allowed, facts)
    for i in range(1, len(facts)):          # each fact left out: blank or stated, the same status whatever the rest
        for p in got:
            if None not in p:
                assert got[p[:i] + (None,) + p[i + 1:]] == got[p]
    assert {got[p] for p in got if p[0] is True} == {"needs_review"} and \
        {got[p] for p in got if p[0] is False} == {"not_applicable"}       # and the one asked does change it


def test_a_storys_line_and_grouped_title_name_only_the_fact_its_card_asks(new_york):
    """The same 1017.2 story: its line and its grouped title's "to give" name only the occupancy group, as its card
    asks (before, both named all five facts while the pane asked one)."""
    rule, allowed = new_york
    story = {"story": [{"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": 60.0,
                                                                    "story_assembly_seating_possible": True}}]}
    item = item_of(rule, story, {}, allowed)
    assert item["reason"] == "Level 1: occupancy group (whether Group I-4) not measured (or not usable)"
    assert item["open"]["inputs"] == ["occupancy group (whether Group I-4) not measured (or not usable)"]
    assert item["open"]["measures"] == ["occupancy group (whether Group I-4)"] and not item["open"]["decide"]


def test_a_review_that_holds_whatever_is_stated_is_the_rows_line(maine):
    """Nothing the row reads can change it and its own review holds at every setting: its line says that review,
    and its grouped title says a person decides, never a fact its cards don't ask."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20", "review_when": [
        {"when": "sprinklered_9_7 or not sprinklered_9_7", "reason": "Held whatever the sprinklers."}]}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert item["reason"] == "Corridor 1: Held whatever the sprinklers."
    assert item["open"]["decide"] is True and not item["open"]["inputs"] and not item["open"]["measures"]


def test_a_problem_working_it_out_asks_every_fact_in_the_cards_the_line_and_the_title(maine, monkeypatch):
    """Never a question lost to a crash: where working out what can change the row fails, every fact is asked, in its
    cards, its line and its grouped title, as before (the cards' own fallback would have left one bare reason)."""
    rule, allowed = maine
    story = {"story": [{"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": 60.0,
                                                                    "story_assembly_seating_possible": True}}]}
    ny_rule = {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.bc_1017_2_travel_distance"]
    ny_allowed = Context.for_jurisdiction(NY).allowed()
    every = item_of(ny_rule, story, {}, ny_allowed)

    def boom(*a, **k):
        raise RuntimeError("a bug")
    for name in ("worked_out", "unasked", "needed"):
        with monkeypatch.context() as m:
            m.setattr(panel_data, name, boom)
            item = item_of(ny_rule, story, {}, ny_allowed)
            assert len(asked(item)) == 5, (name, item["causes"])
            assert item["reason"].count(",") >= 4 and len(item["open"]["inputs"]) >= 5, (name, item["reason"])
    assert len(asked(every)) == 1


def test_gordiums_own_gap_names_every_measure_as_before(maine):
    """A row whose every missing measure is one Gordium doesn't measure yet is Gordium's gap: its line and its card
    name each, as before, though none could change it (a flag that applies whatever they are: a day care, stated)."""
    rule, allowed = maine
    rule = flag_of(rule, "nfpa_day_care_occupancy or corridor_walls_smoke_partitions")
    rule.pop("check")
    gap = each_part.STOPS["not_measured_yet"]
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {},
                           "not_measured": {"corridor_walls_smoke_partitions": gap}}]}
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["open"]["gordium"] == each_part.NOT_MEASURED
    assert "walls smoke partitions" in item["reason"], item["reason"]
    assert any("walls smoke partitions" in c["words"] for c in item["causes"]), item["causes"]


def test_a_fact_that_can_change_it_is_still_asked(maine):
    """30 ft: unsprinklered it fails, sprinklered and supervised it needs review (16-219's 20 ft): both facts asked."""
    rule, allowed = maine
    item = item_of(rule, corridor(30.0), DAY_CARE, allowed)
    assert asked(item) == ["sprinklered_9_7", "sprinkler_supervised_9_7"]


def test_a_fact_that_settles_the_row_alone_from_where_it_stands_is_asked(maine):
    """Review round 2: each of two facts settles the row alone, from where it stands (both blank), though each is no
    use once the other is stated: both are asked (a fact is hidden only where no answer to it changes the row from
    any state, the row's own among them)."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [], "check": "(sprinklered_9_7 or sprinkler_supervised_9_7) or "
                                                             "(not sprinklered_9_7 or not sprinkler_supervised_9_7)"}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    # neither is hidden (each can change the row); the walk reaches the sprinklers first, and either answer to them
    # settles the row, so their supervision waits (#350: a fact the walk never reached is asked next, not now)
    assert can_change(rule, corridor(), DAY_CARE, allowed) == ["sprinkler_supervised_9_7", "sprinklered_9_7"]
    assert asked(item) == ["sprinklered_9_7"]
    # the round's own shape: a change of use, or the walls' marking, each settles a 10 ft dead end alone
    walls = copy.deepcopy(rule) | {"check": "existing_change_of_use or corridor_dead_end_length <= "
                                            "(50 if corridor_walls_smoke_partitions else 20)"}
    item = item_of(walls, corridor(10.0), DAY_CARE, allowed)
    assert sorted(asked(item)) == ["corridor_walls_smoke_partitions", "existing_change_of_use"]


DENSE = sorted({x / 2 for x in range(0, 500)} | {c + d for c in (2, 3, 20, 26, 30, 50, 100, 200, 300, 400) for d in
                                                 (-1e-7, 1e-7, -1e-3, 1e-3, -1, 1)})


def changes_by_sampling(rule, given, values, allowed, fact, others, numbers=()):
    """Whether stating `fact` changes the row from some setting of `others` (each blank or stated; a number in
    `numbers` at every value in DENSE): parts.rows itself, its proofs included."""
    def ways(f):
        return DENSE if f in numbers else (False, True)

    def at(setting):
        g = copy.deepcopy(given)
        (p,) = next(iter(g.values()))
        v = dict(values)
        for f, x in setting.items():
            if x is None:
                continue
            if f in parts.measure_kinds(rule["for_each"]):
                p.setdefault("measures", {})[f] = x
            else:
                v[f] = x
        (row,) = parts.rows(rule, g, v, allowed)
        return row["outcome"]
    for point in itertools.product(*[(None,) + tuple(ways(o)) for o in others]):
        st = dict(zip(others, point))
        now = at({**st, fact: None})
        if any(at({**st, fact: x}) != now for x in ways(fact)):
            return True
    return False


def test_a_number_not_stated_is_tried_at_the_values_the_rule_compares_it_with(maine):
    """`stories` isn't stated: it is tried at 0, 2, 100, between them and beyond (51, 101). The sprinkler fact
    changes nothing (more than 100 stories is more than 2), so it isn't asked; `stories` is. Checked by sampling
    `stories` densely (every half to 250, and either side of each limit) with the sprinklers blank or stated."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [],
                                  "check": "(sprinklered_9_7 and stories > 100) or stories > 2"}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert asked(item) == ["stories"], item["causes"]
    assert item["reason"] == "Corridor 1: stories not measured (or not usable)", item["reason"]
    assert not changes_by_sampling(rule, corridor(), DAY_CARE, allowed, "sprinklered_9_7", ["stories"],
                                   numbers=("stories",))
    assert changes_by_sampling(rule, corridor(), DAY_CARE, allowed, "stories", ["sprinklered_9_7"],
                               numbers=("stories",))


def test_a_real_corridor_rated_0_isnt_asked_its_sprinklers():
    """New York's Table 1020.2 for Groups H-4 and H-5, on a corridor rated 0 hours whose occupant load isn't
    measured: 30 people or fewer it complies (or, in a building with special egress spaces, needs review), more it
    fails; the sprinklers count only beside a rated corridor, so they can't change it and aren't asked. The occupant
    load, the occupancy group and the special egress spaces can, and are."""
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    rule = {r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.bc_table_1020_2_h4_h5"]
    allowed = Context.for_jurisdiction(ny).allowed()
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {"corridor_fire_rating_hours": 0.0}}]}
    item = item_of(rule, given, {}, allowed)
    assert item["status"] == present.REVIEW
    assert sorted(asked(item)) == ["corridor_occupant_load", "occupancy_group", "special_egress_spaces"], \
        item["causes"]
    for fact in ("sprinklered_903_3_1_1", "sprinklered_903_3_1_2"):
        others = ["sprinklered_903_3_1_1", "sprinklered_903_3_1_2", "special_egress_spaces"]
        assert not changes_by_sampling(rule, given, {"occupancy_group": "H-4"}, allowed, fact,
                                       [o for o in others if o != fact] + ["corridor_occupant_load"],
                                       numbers=("corridor_occupant_load",))


def test_a_number_in_arithmetic_keeps_every_fact_asked(maine):
    """A number in arithmetic (or beside another number not stated) can't be bounded so: nothing is left unasked on
    a guess, as before."""
    rule, allowed = maine
    for check in ("(sprinklered_9_7 and stories * 2 > 200) or stories * 2 > 4",
                  "(sprinklered_9_7 and stories > 100) or stories > 2 or stories > corridor_dead_end_least_width"):
        got = item_of(copy.deepcopy(rule) | {"review_when": [], "check": check}, corridor(), DAY_CARE, allowed)
        assert "sprinklered_9_7" in asked(got), (check, got["causes"])


def test_a_number_compared_for_equality_is_tried_beside_each_value(maine):
    """`stories == 3` beside `stories >= 3 and stories <= 3`: within the at-limit band of 3 (3.0000001), the second
    holds and the first doesn't, and only there do the sprinklers decide. A value in that band is tried, so the
    sprinklers are asked."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [], "check": "stories == 3 or (sprinklered_9_7 and stories >= 3 and "
                                                             "stories <= 3)"}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert can_change(rule, corridor(), DAY_CARE, allowed) == ["sprinklered_9_7", "stories"]
    assert asked(item) == ["stories"], item["causes"]        # (the walk reaches `stories` first: the sprinklers next)
    assert changes_by_sampling(rule, corridor(), DAY_CARE, allowed, "sprinklered_9_7", ["stories"],
                               numbers=("stories",))


def test_a_story_not_measured_whose_review_holds_asks_only_what_can_set_it_aside():
    """New York's Table 1017.2 for Group B, on a story whose travel distance isn't measured and whose rooms may seat
    people (its own review then holds wherever it applies): only the occupancy group can change it (B or not), so it
    is the one fact asked, though the travel distance, the sprinklers and the other reviews' facts are blank. Its
    line names it alone."""
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    rule = {r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.bc_table_1017_2_b"]
    allowed = Context.for_jurisdiction(ny).allowed()
    story = {"story": [{"id": "L1", "name": "Level 1", "measures": {"story_assembly_seating_possible": True}}]}
    item = item_of(rule, story, {}, allowed)
    assert item["status"] == present.REVIEW
    assert asked(item) == ["occupancy_group"], item["causes"]
    assert item["reason"] == "Level 1: occupancy group (the building's one group, or mixed) not measured (or not " \
                             "usable)"
    assert not changes_by_sampling(rule, story, {"occupancy_group": "B"}, allowed, "egress_travel_distance",
                                   ["sprinklered_903_3_1_1", "special_egress_spaces", "assembly_fixed_seating"],
                                   numbers=("egress_travel_distance",))


def test_listed_values_the_formulas_dont_tell_apart_are_tried_once():
    """The occupancy group is tried at one value of each kind the formulas tell apart (an R group, mixed, any
    other), never at all of them; a group compared otherwise is tried at every value."""
    rule = {"check": 'occupancy_group in ["R-1", "R-2"] or occupancy_group == "mixed"'}
    every = ("A-1", "B", "R-1", "R-2", "mixed")
    assert panel_data._text_values(rule, "occupancy_group", every) == ("A-1", "R-1", "mixed")
    assert panel_data._text_values({"check": "occupancy_group == use"}, "occupancy_group", every) == every


def test_the_outcome_kept_by_its_measures_values_is_the_checkers_own():
    """panel_data._part_outcome (each formula's answer kept by the values it reads) gives parts.part_outcome's
    answer on every real rule for each part, at random settings of what it reads (each blank, or a value)."""
    import random
    rnd = random.Random(3)
    for law in ("maine/maine_state", "new_york/new_york_state", "new_york/new_york_state_building"):
        folder = REPO / "regulations/jurisdictions" / law
        allowed = Context.for_jurisdiction(folder).allowed()
        for rule in load(next((folder / "5_building_code_rules/drafted").glob("general.yaml")))["rules"]:
            if not parts.is_part_rule(rule):
                continue
            kinds = panel_data._kinds(allowed, parts.measure_kinds(rule["for_each"]))
            memo = {}
            for _ in range(12):
                values = {}
                for n in parts.formula_names(rule):
                    k = kinds.get(n)
                    pick = rnd.random()
                    if pick < 0.3:
                        continue
                    values[n] = rnd.choice((False, True)) if k == "boolean" else rnd.choice(sorted(k)) if \
                        isinstance(k, frozenset) and k else rnd.choice((0.0, 1.0, 10.0, 30.0, 50.0, 75.0, 250.0))
                assert panel_data._part_outcome(rule, values, allowed, memo) == \
                    parts.part_outcome(rule, values, allowed), (rule["id"], values)


def test_a_review_that_holds_whatever_is_stated_is_said_in_place_of_facts_that_change_nothing(maine):
    """Nothing the row reads can change it: the rule's own review holds at every setting. That review is the row's
    cause, and the facts aren't asked (before, they were the only cards and the review wasn't shown at all)."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20", "review_when": [
        {"when": "sprinklered_9_7 or not sprinklered_9_7", "reason": "Held whatever the sprinklers."}]}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert [(c["kind"], c["words"]) for c in item["causes"]] == [(panel_data.DECIDE, "Held whatever the sprinklers.")]


def test_a_row_never_loses_its_reason_when_nothing_it_reads_changes_it(maine):
    """Nothing the row reads changes it (one review of its own holds with the sprinklers yes, another with them no),
    and no one review holds whatever is stated: the fact stays asked, as before, never a bare "needs review"."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 50", "review_when": [
        {"when": "sprinklered_9_7", "reason": "Held sprinklered."},
        {"when": "not sprinklered_9_7", "reason": "Held unsprinklered."}]}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW and asked(item) == ["sprinklered_9_7"], item["causes"]


def flag_of(rule, applies_when, check="corridor_dead_end_length <= (50 if sprinklered_9_7 else 20)"):
    return copy.deepcopy(rule) | {"kind": "flag", "review_when": [], "applies_when": applies_when, "check": check}


def test_a_flag_asks_the_figures_that_can_set_it_aside_and_those_its_person_decides_with(maine):
    """A flag needs review wherever it applies (parts.rows). Whether it is a day care can set it aside: asked. The
    change of use can't (the building isn't an existing day care, so the flag applies whatever it is): not asked.
    The sprinklers its check reads can't change Gordium's status either, but they are what the person decides with:
    asked. Brute force: every setting of the three, blank or stated, through the checker."""
    rule, allowed = maine
    flag = flag_of(rule, "nfpa_day_care_occupancy and (not day_care_existing or existing_change_of_use)")
    building = {"day_care_existing": False}
    item = item_of(flag, corridor(), building, allowed)
    assert item["status"] == present.REVIEW
    assert asked(item) == ["nfpa_day_care_occupancy", "sprinklered_9_7"], item["causes"]
    assert [c["words"] for c in item["causes"] if c["kind"] == panel_data.DECIDE] == [panel_data.FLAG_WORDS]
    got = statuses(flag, corridor(), building, allowed,
                   ["nfpa_day_care_occupancy", "existing_change_of_use", "sprinklered_9_7"])
    assert {got[(d, None, None)] for d in (None, False, True)} != {got[(None, None, None)]}   # the day care can
    assert all(got[(d, None, s)] == got[(d, c, s)] for d in (None, False, True) for c in (False, True)
               for s in (None, False, True))                                                # the change of use can't
    # its line and its grouped title name the same facts as its cards
    assert "change of use" not in item["reason"] and "nfpa day care occupancy" in item["reason"], item["reason"]
    assert [w.split(" not measured")[0] for w in item["open"]["inputs"]] == ["nfpa day care occupancy",
                                                                            "sprinklered 9 7"], item["open"]


def test_a_flag_whose_figures_none_can_set_aside_keeps_its_own_card_alone(maine):
    """A flag that applies whatever is still blank (a day care, stated; the change of use can't set it aside), its
    check reading only what is measured: no figure is asked, its own card (a person decides) is the row's cause, and
    its line and grouped title name none of them."""
    rule, allowed = maine
    flag = flag_of(rule, "nfpa_day_care_occupancy or existing_change_of_use", "corridor_dead_end_length <= 20") | {
        "title": "Dead ends"}
    item = item_of(flag, corridor(), {"nfpa_day_care_occupancy": True}, allowed)
    assert item["status"] == present.REVIEW
    assert [(c["kind"], c["words"]) for c in item["causes"]] == [(panel_data.DECIDE, panel_data.FLAG_WORDS)]
    assert item["reason"] == "Corridor 1: Dead ends: needs review"
    assert item["open"]["decide"] is True and not item["open"]["inputs"], item["open"]


def test_a_flag_reading_a_number_not_stated_asks_every_figure_that_can_set_it_aside(maine):
    """A flag that applies only past 20 ft, sprinklered: the dead end's length and the sprinklers can each set it
    aside, so both are asked."""
    rule, allowed = maine
    flag = flag_of(rule, "corridor_dead_end_length > 20 and sprinklered_9_7")
    item = item_of(flag, {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}}]}, DAY_CARE, allowed)
    assert sorted(asked(item)) == ["corridor_dead_end_length", "sprinklered_9_7"], item["causes"]


def test_under_an_open_questions_readings_a_fact_that_changes_nothing_isnt_asked(maine):
    """30 ft or 25 ft (question 7's two readings), the review condition left out: unsprinklered both fail,
    sprinklered and supervised both comply; with only `sprinklered_9_7` stated yes, supervision decides. Both facts
    can change it, so both are asked; with the limit 50 ft whatever the sprinklers, neither can, and neither is."""
    rule, allowed = maine
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": 30.0, "named": {"door_ends_dead_end": "without_door"}},
        {"value": 25.0, "named": {"door_ends_dead_end": "with_door"}}]}}]}
    plain = copy.deepcopy(rule) | {"review_when": []}
    assert asked(item_of(plain, given, DAY_CARE, allowed)) == ["sprinklered_9_7", "sprinkler_supervised_9_7"]
    wide = copy.deepcopy(rule) | {"review_when": [], "check": "corridor_dead_end_length <= (50 if sprinklered_9_7 "
                                                              "and sprinkler_supervised_9_7 else 50) and "
                                                              "corridor_dead_end_length <= 26"}
    item = item_of(wide, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW and not asked(item)
    assert any(c["key"].startswith("question:") or c["kind"] == panel_data.DECIDE for c in item["causes"])


def test_facts_that_settle_it_only_together_beside_one_asked_are_never_hidden(maine):
    """The fact read first is asked; once it is stated yes, two others settle the row only together (each is no use
    once the other is stated): hiding both would leave the row in review with nothing asked. Neither is hidden."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [], "check": "existing_change_of_use and ((sprinklered_9_7 or "
                                  "sprinkler_supervised_9_7) or (not sprinklered_9_7 or not sprinkler_supervised_9_7))"}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert can_change(rule, corridor(), DAY_CARE, allowed) == ["existing_change_of_use", "sprinkler_supervised_9_7",
                                                               "sprinklered_9_7"]
    assert asked(item) == ["existing_change_of_use", "sprinklered_9_7"]     # (the walk's: the supervision next)


def test_a_fact_the_walk_never_reaches_is_asked_where_it_settles_the_row(maine):
    """Review round 1: panel_data.needed stops at a listed text fact, so it never reached `existing_change_of_use`;
    its one fact found (the use, which can't change the row: it is "one" or "two" either way) hidden, the row asked
    nothing ("needs review" alone) though stating the change of use settles it. Every fact that can change the row
    is asked, reached or not."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20", "review_when": [
        {"when": "(use == \"one\" or use == \"two\") and existing_change_of_use", "reason": "r"}]}
    listed = {**allowed, "use": {"one", "two"}}
    item = item_of(rule, corridor(10.0), DAY_CARE, listed)
    assert item["status"] == present.REVIEW
    assert asked(item) == ["existing_change_of_use"], item["causes"]


def test_the_none_row_asks_as_before(maine):
    """Review round 1: the rule's "none" row (no corridors) is decided by parts._none_outcome, which never reads the
    check nor a review condition about a corridor: it isn't worked out here, so its facts are asked as before (it
    said a corridor's review, about no corridor, and hid the fact that decides it)."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_walls_smoke_partitions", "when_none": "fail", "review_when": [
        {"when": "sprinklered_9_7", "reason": "Building review."},
        {"when": "corridor_in_work_area or not corridor_in_work_area", "reason": "Part review."}]}
    item = item_of(rule, {"corridor": []}, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert "sprinklered_9_7" in asked(item)
    assert not any(c["words"] == "Part review." for c in item["causes"])


def test_a_fact_that_matters_under_one_reading_only_is_asked(maine):
    """Review round 1: 15 ft with the door (it complies whatever the sprinklers) or 30 ft without (sprinklered it
    complies): the sprinklers matter only under the second reading, and are asked."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [],
                                  "check": "(corridor_dead_end_length <= 20 or sprinklered_9_7) and "
                                           "sprinkler_supervised_9_7"}
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": 30.0, "named": {"door_ends_dead_end": "without_door"}},
        {"value": 15.0, "named": {"door_ends_dead_end": "with_door"}}]}}]}
    item = item_of(rule, given, DAY_CARE, allowed)
    assert sorted(asked(item)) == ["sprinkler_supervised_9_7", "sprinklered_9_7"]


def test_a_fact_that_matters_only_at_the_last_settings_is_asked(maine):
    """Review round 1: the sprinklers decide only once the change of use and the supervision are both stated yes
    (the last of the settings tried): asked."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [], "check": "not (existing_change_of_use and "
                                                             "sprinkler_supervised_9_7) or sprinklered_9_7"}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert asked(item) == ["existing_change_of_use", "sprinkler_supervised_9_7", "sprinklered_9_7"]


def test_a_rule_it_cant_read_is_never_a_crash(maine):
    """Review round 1: a review condition that isn't a mapping, or a part whose measures aren't, is left as it was
    (unasked works nothing out), never an error that would replace the row's cards with one bare reason."""
    rule, allowed = maine
    kinds = panel_data._kinds(allowed, parts.measure_kinds("corridor"))
    own = set(parts.measure_kinds("corridor"))
    bad = copy.deepcopy(rule) | {"review_when": ["sprinklered_9_7"]}
    assert panel_data.unasked(bad, DAY_CARE, kinds, allowed, {"id": "c", "measures": {}}, own) == (set(), [], None)
    panel_data.unasked(rule, DAY_CARE, kinds, allowed, {"id": "c", "measures": [1]}, own)     # no error


def test_a_review_that_holds_under_one_reading_only_is_never_the_rows_whole_cause(maine):
    """Review round 2: a review holding whatever the sprinklers, but under the 30 ft reading only (the first of the
    combinations tried), never stands for the row in place of its asks: the question is still asked."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 40", "review_when": [
        {"when": "corridor_dead_end_length > 25 and (sprinklered_9_7 or not sprinklered_9_7)", "reason": "Long."}]}
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": 15.0, "named": {"door_ends_dead_end": "without_door"}},
        {"value": 30.0, "named": {"door_ends_dead_end": "with_door"}}]}}]}
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert not any(c["words"] == "Long." for c in item["causes"]), item["causes"]


def test_a_real_stair_asks_for_its_landing_and_whether_it_is_exterior():
    """Review round 2, on New York's own R318.7.6 (top landing): a door at the top that is exterior, doesn't swing
    over the stair, two risers; whether there is a landing and whether the stair is exterior not given. A landing
    alone settles it (it complies), so it is asked beside whether the stair is exterior, as on main (hidden when a
    fact was tried only with the others stated)."""
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state"
    rule = {r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.r318_7_6_stair_top_landing"]
    given = {"stair": [{"id": "s", "name": "Stair 1", "measures": {
        "stair_top_door": True, "stair_top_door_exterior": True, "stair_top_door_swings_over": False,
        "stair_riser_count": 2}}]}
    item = item_of(rule, given, {}, Context.for_jurisdiction(ny).allowed())
    assert item["status"] == present.REVIEW
    assert sorted(asked(item)) == ["stair_exterior", "stair_top_landing"], item["causes"]


def test_a_row_with_more_settings_than_the_cap_asks_as_before(new_york, monkeypatch):
    """Review round 3: past MAX_ASK_TRIALS evaluations nothing is worked out, so every fact the walk reaches is
    asked, as before (here the 1017.2 story's five)."""
    rule, allowed = new_york
    monkeypatch.setattr(panel_data, "MAX_ASK_TRIALS", 1)
    story = {"story": [{"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": 60.0,
                                                                    "story_assembly_seating_possible": True}}]}
    assert len(asked(item_of(rule, story, {}, allowed))) == 5


def test_an_open_question_that_changes_nothing_isnt_asked_beside_the_review_that_holds(maine):
    """Review round 3: 30 ft or 25 ft, a review holding whatever the sprinklers under both readings: neither the
    sprinklers nor the open question can change the row, so the review is its one cause."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 40", "review_when": [
        {"when": "sprinklered_9_7 or not sprinklered_9_7", "reason": "Held."}]}
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": 30.0, "named": {"door_ends_dead_end": "without_door"}},
        {"value": 25.0, "named": {"door_ends_dead_end": "with_door"}}]}}]}
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert [c["words"] for c in item["causes"]] == ["Held."], item["causes"]


def test_a_part_that_may_not_be_one_asks_the_walks_facts_as_before(maine):
    """Review round 3: where something besides the rule holds the row (the corridor may not be one), no fact is
    added past the walk's own: none can change the row while that stands."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20", "review_when": [
        {"when": "(use == \"one\" or use == \"two\") and existing_change_of_use", "reason": "r"}]}
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {"corridor_dead_end_length": 10.0},
                           "maybe": "it may be a room"}]}
    item = item_of(rule, given, DAY_CARE, {**allowed, "use": {"one", "two"}})
    assert item["status"] == present.REVIEW and "existing_change_of_use" not in asked(item), item["causes"]


def readings_30_25():
    return {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": 30.0, "named": {"door_ends_dead_end": "without_door"}},
        {"value": 25.0, "named": {"door_ends_dead_end": "with_door"}}]}}]}


def test_a_review_held_where_the_rule_may_not_apply_never_stands_for_the_question(maine):
    """Review round 4: the review holds whatever the sprinklers, but under the 25 ft reading the rule doesn't apply:
    the open question can still change the row (to not applicable), so it is asked, never left out for the review."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"applies_when": "corridor_dead_end_length > 26",
                                  "check": "corridor_dead_end_length <= 40",
                                  "review_when": [{"when": "sprinklered_9_7 or not sprinklered_9_7",
                                                   "reason": "Held."}]}
    item = item_of(rule, readings_30_25(), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert any(c["key"].startswith("question:") for c in item["causes"]), item["causes"]


def test_a_rows_own_review_with_a_semicolon_in_it_is_still_the_rules_own(maine):
    """Review round 4: a review reason holding "; " (as Maine 16.2.5.2's own does) is the rule's own, whole: the row
    is worked out, so the fact no answer moves isn't asked and the review is its cause."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 40", "review_when": [
        {"when": "sprinklered_9_7", "reason": "Sprinklered."},
        {"when": "corridor_dead_end_length > 20", "reason": "Over 20 ft; a person checks."}]}
    item = item_of(rule, readings_30_25(), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert [c["words"] for c in item["causes"]] == ["Over 20 ft; a person checks."], item["causes"]


def test_limits_too_close_or_too_large_to_tell_apart_keep_every_fact_asked():
    """Past MAX_THRESHOLD, a limit's at-limit band (a billionth of the number) can reach the next limit's, and two
    limits closer than MIN_THRESHOLD_GAP can share one: the number isn't worked out, so every fact is asked. In
    reach, each limit, one between each two and one beyond are tried."""
    kinds = {"stories": "number"}
    assert panel_data._number_values({"check": "stories <= 999999 or stories >= 999999.0015"}, "stories", {}, kinds,
                                     {}, [{}]) is None
    assert panel_data._number_values({"check": "stories <= 2 or stories >= 2.0001"}, "stories", {}, kinds, {},
                                     [{}]) is None
    assert panel_data._number_values({"check": "stories <= 2 or stories > 100"}, "stories", {}, kinds, {},
                                     [{}]) == (0.0, 1.0, 2.0, 51.0, 100.0, 101.0)


def readings_of(*pairs):
    return {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": v, "named": {"door_ends_dead_end": n}} for v, n in pairs]}}]}


def test_an_open_questions_row_names_in_its_grouped_title_the_facts_its_cards_ask(maine):
    """Review round 1: a row whose reason is an open question (30 ft or 25 ft), its cards asking the sprinklers and
    their supervision beside the question: its grouped title lists those two to give, as the cards ask them. (Merge
    train 2: both readings fail 20 ft, so no answer to the question changes the row and, since main's 2026-11-30 fix
    (parts._under_readings), the question isn't said: its line names the two facts.)"""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": []}
    item = item_of(rule, readings_of((30.0, "without_door"), (25.0, "with_door")), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW and "open question" not in item["reason"]
    assert item["reason"] == ("Corridor 1: sprinklered 9 7, sprinkler supervised 9 7 not measured (or not usable)")
    assert asked(item) == ["sprinklered_9_7", "sprinkler_supervised_9_7"], item["causes"]
    assert sorted(w.split(" not measured")[0] for w in item["open"]["inputs"]) == [
        "sprinkler supervised 9 7", "sprinklered 9 7"], item["open"]
    assert sorted(item["open"]["measures"]) == ["sprinkler supervised 9 7", "sprinklered 9 7"], item["open"]


def test_an_open_question_that_decides_whatever_the_facts_is_the_rows_one_card(maine):
    """Review round 1: 30 ft or 15 ft against 20 ft, the review condition reading the sprinklers only past 100 ft:
    it fails at 30 and complies at 15 whatever the sprinklers, so only the open question can change the row. It is
    the one card; the sprinklers, before asked as a fallback (no review of the rule's own holds), aren't, and the
    line and title name no fact."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20", "review_when": [
        {"when": "sprinklered_9_7 and corridor_dead_end_length > 100", "reason": "Long."}]}
    given = readings_of((30.0, "with_door"), (15.0, "without_door"))
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW and "open question" in item["reason"]
    assert [c["key"].split(":")[0] for c in item["causes"]] == ["question"] and not asked(item), item["causes"]
    assert not item["open"]["inputs"] and "sprinkler" not in item["reason"], item["open"]
    for one in ((30.0, "with_door"),), ((15.0, "without_door"),):             # each answer, the sprinklers any way
        got = statuses(rule, readings_of(*one), DAY_CARE, allowed, ["sprinklered_9_7"])
        assert len(set(got.values())) == 1, (one, got)


def test_a_fact_that_decides_the_row_once_the_question_is_answered_is_asked_beside_it(maine):
    """Review round 2: the open question (30 ft or 15 ft) can't be settled by the sprinklers taken across both
    readings, but once it is answered they decide: at 15 ft, unsprinklered it complies; at 30 ft, sprinklered its
    own review holds. Each answer of the question is a setting the facts are tried from, so the sprinklers are
    asked beside the question (#346 asked them; the question's card alone hid them)."""
    rule, allowed = maine
    for r in (rule, copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20", "review_when": [
            {"when": "sprinklered_9_7", "reason": "Sprinklered: a person checks."}]}):
        item = item_of(r, readings_of((30.0, "with_door"), (15.0, "without_door")), DAY_CARE, allowed)
        assert item["status"] == present.REVIEW
        assert "sprinklered_9_7" in asked(item), (r["check"], item["causes"])
        assert any(c["key"].startswith("question:") for c in item["causes"]), item["causes"]
    got = statuses(rule, readings_of((15.0, "without_door")), DAY_CARE, allowed, ["sprinklered_9_7"])
    assert got[(None,)] != got[(False,)]                            # answered, the sprinklers change it


def test_the_review_that_holds_is_said_once(maine):
    """Review round 2: two review conditions with the same reason, each holding whatever the sprinklers under both
    readings (though not before they are stated, so the row's reason is the open question): the line and the grouped
    title say it once, as the card does."""
    rule, allowed = maine
    held = "(sprinklered_9_7 and corridor_dead_end_length > 20) or (not sprinklered_9_7 and corridor_dead_end_length > 10)"
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= (50 if sprinklered_9_7 else 20)",
                                  "review_when": [{"when": held, "reason": "Held."},
                                                  {"when": held + " or sprinklered_9_7", "reason": "Held."}]}
    item = item_of(rule, readings_of((30.0, "with_door"), (40.0, "without_door")), DAY_CARE, allowed)
    assert [c["words"] for c in item["causes"]] == ["Held."], item["causes"]
    assert item["reason"] == "Corridor 1: Held." and item["open"]["notes"] == ["Held."], (item["reason"], item["open"])


def test_an_open_question_no_answer_moves_beside_a_review_that_holds_is_said_as_that_review(maine):
    """Review round 1: 30 ft or 40 ft, the rule's own review holding at either whatever the sprinklers: its one card
    is that review (no answer to the question moves the row), and its line and grouped title say the same review,
    never the question."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= (50 if sprinklered_9_7 else 20)",
                                  "review_when": [{"when": "(sprinklered_9_7 and corridor_dead_end_length > 20) or "
                                                           "(not sprinklered_9_7 and corridor_dead_end_length > 10)",
                                                   "reason": "Held."}]}
    item = item_of(rule, readings_of((30.0, "with_door"), (40.0, "without_door")), DAY_CARE, allowed)
    assert [c["words"] for c in item["causes"]] == ["Held."], item["causes"]
    assert item["reason"] == "Corridor 1: Held." and item["open"]["notes"] == ["Held."], (item["reason"], item["open"])


def test_a_number_in_a_chain_a_list_or_beside_a_reading_is_tried_at_each_value_it_is_compared_with():
    """Review round 1 (test gap): a chain (`26 <= stories <= 30`) gives both its limits; `in` a list gives each value
    and a value in each one's at-limit band (it compares for equality); a value read from an open question's
    readings (30 ft or 25 ft) gives each reading's."""
    kinds = {"stories": "number", "corridor_dead_end_length": "number"}
    assert panel_data._number_values({"check": "26 <= stories <= 30"}, "stories", {}, kinds, {}, [{}]) == (
        0.0, 13.0, 26.0, 28.0, 30.0, 31.0)
    got = panel_data._number_values({"check": "stories in [2, 3]"}, "stories", {}, kinds, {}, [{}])
    assert {2.0, 3.0, 2.0 - panel_data.NEAR, 2.0 + panel_data.NEAR, 3.0 + panel_data.NEAR} <= set(got)
    got = panel_data._number_values({"check": "stories <= corridor_dead_end_length"}, "stories", {}, kinds, {},
                                    [{"corridor_dead_end_length": 30.0}, {"corridor_dead_end_length": 25.0}])
    assert {25.0, 30.0} <= set(got)
    assert panel_data._number_values({"check": "stories <= corridor_dead_end_length"}, "stories", {}, kinds, {},
                                     [{}]) is None                      # beside another number not stated


def test_a_fact_only_a_settled_formula_or_an_unreached_one_reads_is_never_tried():
    """Review round 1 (test gap): panel_data._live. A formula already true or false on what is stated can't change
    (the sprinklers stated yes settle `sprinklered_9_7 or stories > 2`), and where a review condition already holds
    the check is never reached: neither's measures are live."""
    kinds = {"sprinklered_9_7": "boolean", "stories": "number", "fc": "boolean"}
    rule = {"kind": "rule", "check": "sprinklered_9_7 or stories > 2", "review_when": [{"when": "fc"}]}
    assert panel_data._live(rule, {"sprinklered_9_7": True}, kinds, [{}]) == {"fc"}
    assert panel_data._live(rule, {}, kinds, [{}]) == {"fc", "sprinklered_9_7", "stories"}
    assert panel_data._live(rule, {"fc": True}, kinds, [{}]) == set()
    assert panel_data._live(rule | {"applies_when": "stories > 3"}, {"fc": True}, kinds, [{}]) == {"stories"}


def test_a_question_row_with_no_review_condition_is_worked_out(maine):
    """Review round 2 of #350: a rule with no review condition, every fact left unasked beside its open question
    (30 ft or 15 ft: it fails or complies whatever the change of use is): worked out, never a crash that asks all."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20 or (existing_change_of_use and "
                                           "corridor_dead_end_length <= 10)"}
    rule.pop("review_when", None)
    given = readings_of((30.0, "with_door"), (15.0, "without_door"))
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert [c["key"].split(":")[0] for c in item["causes"]] == ["question"] and not asked(item), item["causes"]
    (row,) = parts.rows(rule, given, DAY_CARE, allowed)
    panel_data._WORKED.clear()
    assert panel_data.worked_out(rule, row, given["corridor"][0], DAY_CARE, allowed) == (
        {"existing_change_of_use"}, [], [])


def test_two_flags_whose_formulas_read_alike_in_other_places_are_worked_out_each_on_its_own():
    """Review round 2 of #350: a flag whose applies_when reads `f or g` and one whose check reads the same: the first
    can leave `g` unasked (f stated yes sets nothing aside), the second asks it (what its person decides with),
    whichever is worked out first (the answers kept for rows alike are kept by each formula's place)."""
    kinds = {"f": "boolean", "g": "boolean"}
    part = {"id": "s", "measures": {}}
    applies = {"kind": "flag", "for_each": "stair", "applies_when": "f or g"}
    check = {"kind": "flag", "for_each": "stair", "check": "f or g"}
    panel_data._WORKED.clear()
    assert panel_data.unasked(applies, {"f": True}, kinds, kinds, part, set())[0] == {"g"}
    assert panel_data.unasked(check, {"f": True}, kinds, kinds, part, set()) == (set(), [], ["g"])


def test_an_open_question_no_answer_moves_never_stands_alone(maine):
    """Review round 3: 30 ft or 40 ft, past 20 ft a person's check either way (the fire marshal's sprinklered, the
    owner's unsprinklered): no answer to the question moves the row, so its card alone would be nothing to act on.
    The sprinklers, which pick whose check it is, are asked, as before."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 10", "review_when": [
        {"when": "sprinklered_9_7 and corridor_dead_end_length > 20", "reason": "Sprinklered: the fire marshal's."},
        {"when": "not sprinklered_9_7 and corridor_dead_end_length > 20", "reason": "Unsprinklered: the owner's."}]}
    item = item_of(rule, readings_of((30.0, "with_door"), (40.0, "without_door")), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert "sprinklered_9_7" in asked(item), item["causes"]


def test_a_hidden_measure_gordium_doesnt_measure_isnt_named_in_the_title(maine):
    """Review round 3: the corridor's smoke partitions, a measure Gordium doesn't measure yet, can't change the row
    (10 ft is within 20 ft whatever they are); the sprinklers' review can. The grouped title's "not read yet" doesn't
    name the partitions, as no card asks them."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20 or corridor_walls_smoke_partitions",
                                  "review_when": [{"when": "sprinklered_9_7", "reason": "Sprinklered."}]}
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {"corridor_dead_end_length": 10.0},
                           "not_measured": {"corridor_walls_smoke_partitions": each_part.STOPS["not_measured_yet"]}}]}
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW and asked(item) == ["sprinklered_9_7"], item["causes"]
    assert item["open"]["gordium"] is None and not item["open"]["gaps"], item["open"]


def test_an_open_questions_row_names_a_measure_gordium_doesnt_measure_as_not_read_yet(maine):
    """Review round 4 (test gap): beside the open question (30 ft or 25 ft), the corridor's smoke partitions decide
    the limit (50 ft or 20 ft) and Gordium doesn't measure them yet: the grouped title names them under "not read
    yet", never as something to give. (Merge train 2: both readings comply at 50 ft and fail at 20, so no answer to
    the question changes the row and, since main's 2026-11-30 fix, the question isn't said: the line names them.)"""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [], "check": "corridor_dead_end_length <= "
                                                             "(50 if corridor_walls_smoke_partitions else 20)"}
    given = readings_of((30.0, "without_door"), (25.0, "with_door"))
    given["corridor"][0]["not_measured"] = {"corridor_walls_smoke_partitions": each_part.STOPS["not_measured_yet"]}
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW and "open question" not in item["reason"]
    assert "corridor walls smoke partitions not measured: Gordium doesn't measure this yet" in item["reason"]
    assert item["open"]["gaps"] == ["corridor walls smoke partitions"] and not item["open"]["inputs"], item["open"]


def test_a_limit_just_below_zero_keeps_every_fact_asked():
    """Review round 3 of #350 (test gap): a limit in 0's at-limit band from below (`stories > -0.0000005`) would make
    0 and a value just above it compare differently than the values tried show: not worked out, every fact asked."""
    kinds = {"stories": "number"}
    assert panel_data._number_values({"check": "stories > 2.9999995 - 3"}, "stories", {}, kinds, {}, [{}]) is None
    assert panel_data._number_values({"check": "stories > 0 - 3"}, "stories", {}, kinds, {}, [{}]) == (0.0, 1.0)


def test_rows_alike_share_an_answer_only_with_the_same_values_readings_and_question():
    """Review round 3 of #350 (test gap): the answer kept for rows alike is kept by what is stated, the open
    question's readings and whether the row's reason is that question: a row with other values or readings is
    worked out on its own."""
    kinds = {"b": "boolean", "c": "boolean", "k": "number", "stair_riser_height": "number"}
    part = {"id": "s", "measures": {}}
    rule = {"kind": "rule", "for_each": "stair", "check": "(k > 3 and b) or c"}
    panel_data._WORKED.clear()
    assert panel_data.unasked(rule, {"k": 1.0}, kinds, kinds, part, set())[0] == {"b"}
    assert panel_data.unasked(rule, {"k": 5.0}, kinds, kinds, part, set()) == (set(), [], ["b", "c"])

    def read(*values):
        return {"id": "s", "measures": {}, "readings": {"stair_riser_height": [
            {"value": v, "named": {"q": a}} for v, a in zip(values, "ab")]}}
    rule = {"kind": "rule", "for_each": "stair", "check": "(stair_riser_height <= 4 and b) or c"}
    own = {"stair_riser_height"}
    panel_data._WORKED.clear()
    assert "b" in panel_data.unasked(rule, {}, kinds, kinds, read(5.0, 6.0), own)[0]
    assert "b" not in panel_data.unasked(rule, {}, kinds, kinds, read(3.0, 5.0), own)[0]
    key_rule = {"kind": "rule", "for_each": "stair", "check": "stair_riser_height <= 4 or (b and stair_riser_height > 100)"}
    panel_data._WORKED.clear()
    assert panel_data.unasked(key_rule, {}, kinds, kinds, read(3.0, 5.0), own, question=True)[2] == []
    assert panel_data.unasked(key_rule, {}, kinds, kinds, read(3.0, 5.0), own)[2] is None


def stair_unasked(rule, known, allowed, part=None):
    panel_data._WORKED.clear()
    kinds = panel_data._kinds(allowed, parts.measure_kinds("stair"))
    return panel_data.unasked({"id": "t", "kind": "rule", "for_each": "stair", "when_none": "not_applicable", **rule},
                              known, kinds, allowed, part or {"id": "p", "measures": {}},
                              set(parts.measure_kinds("stair")))


def test_a_review_settled_false_leaves_the_check_live():
    """Review round 4 of #350 (test gap): a review condition stated false is settled, but it doesn't hold: the check
    is still reached, so its fact (which decides fail or pass) is asked."""
    allowed = {"a": "boolean", "fc": "boolean", "c": "boolean"}
    got = stair_unasked({"check": "a", "applies_when": "c", "review_when": [{"when": "fc", "reason": "r"}]},
                        {"fc": False}, allowed)
    assert got == (set(), [], ["a", "c"])


def test_each_reading_of_the_open_question_is_tried_on_its_own():
    """Review round 4 of #350 (test gap): riser 3 under one answer, 5 under the other; the review holds only at 3.
    Answered the second way, `c` decides fail or pass, so it is asked: a formula settled under one reading isn't
    settled, and each answer is its own reading."""
    allowed = {"c": "boolean", "d": "boolean"}
    part = {"id": "p", "measures": {}, "readings": {"stair_riser_height": [
        {"value": 3.0, "named": {"q": "a"}}, {"value": 5.0, "named": {"q": "b"}}]}}
    got = stair_unasked({"check": "stair_riser_height <= 4 or c", "applies_when": "d",
                         "review_when": [{"when": "stair_riser_height < 4", "reason": "held"}]}, {}, allowed, part)
    assert got == (set(), [], ["c", "d"])


def test_a_number_compared_as_not_equal_is_tried_beside_each_value():
    """Review round 4 of #350 (test gap): `x != 4` alone (no `==`): within 4's at-limit band but off 4 itself, `a`
    decides; a value there is tried, so `a` is asked."""
    allowed = {"a": "boolean", "x": "number"}
    got = stair_unasked({"check": "(x != 4 and x >= 4 and x <= 4 and a) or x < 3 or x > 5"}, {}, allowed)
    assert got == (set(), [], ["a", "x"])


def test_rows_alike_share_an_answer_only_with_the_same_kinds():
    """Review round 4 of #350 (test gap): the same rule on the same stated text, listed in one place and open text
    in another (never usable there): each is worked out on its own, never one's answer kept for the other."""
    rule = {"id": "t", "kind": "rule", "for_each": "stair", "check": '(t == "x" and a) or (t == "y" and b)'}
    part = {"id": "p", "measures": {}}
    panel_data._WORKED.clear()
    got = {}
    for name, allowed in (("listed", {"a": "boolean", "b": "boolean", "t": ["x", "y"]}),
                          ("open", {"a": "boolean", "b": "boolean", "t": "text"})):
        kinds = panel_data._kinds(allowed, parts.measure_kinds("stair"))
        got[name] = panel_data.unasked(rule, {"t": "x"}, kinds, allowed, part, set())
    assert got == {"listed": ({"b"}, [], ["a"]), "open": (set(), [], ["a", "b"])}, got


def test_the_search_stops_at_its_budget(monkeypatch):
    """Review round 4 of #350 (test gap): every stated setting fits the budget (2 ** 7), but proving six facts can't
    change the row needs settings with facts blank too: the search stops at its budget and asks every fact, as
    before; with room, it leaves the six unasked."""
    allowed = {f: "boolean" for f in "abcdefg"}
    rule = {"check": "a or (b and a) or (c and a) or (d and a) or (e and a) or (f and a) or (g and a)"}
    monkeypatch.setattr(panel_data, "MAX_ASK_TRIALS", 2 ** 7)
    assert stair_unasked(rule, {}, allowed)[2] is None
    monkeypatch.setattr(panel_data, "MAX_ASK_TRIALS", 4096)
    assert stair_unasked(rule, {}, allowed) == (set("bcdefg"), [], ["a"])


def test_a_fact_the_walk_never_reached_is_asked_once_the_walks_are_answered(maine):
    """#350, the coordinator's decision under Ben's standing autonomy: as few questions as possible. The walk stops
    at the first fact a formula lacks: `stories` here. The sprinklers can change the row too (within 3's at-limit
    band), but the walk never reached them, so they wait: asked once `stories` is stated and the row still waits on
    them. The row stays in review meanwhile (it can't pass early), and is never left asking nothing: answered at 3
    it complies; just past 3 it asks the sprinklers; where the walk reaches nothing, the facts that can change it are
    asked at once (test_a_fact_the_walk_never_reaches_is_asked_where_it_settles_the_row)."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [], "check": "stories == 3 or (sprinklered_9_7 and stories >= 3 and "
                                                             "stories <= 3)"}
    item = item_of(rule, corridor(), DAY_CARE, allowed)
    assert item["status"] == present.REVIEW and asked(item) == ["stories"], item["causes"]
    assert item["reason"] == "Corridor 1: stories not measured (or not usable)", item["reason"]
    assert [w.split(" not measured")[0] for w in item["open"]["inputs"]] == ["stories"], item["open"]
    after = item_of(rule, corridor(), {**DAY_CARE, "stories": 3.0000005}, allowed)
    assert after["status"] == present.REVIEW and asked(after) == ["sprinklered_9_7"], after["causes"]
    assert item_of(rule, corridor(), {**DAY_CARE, "stories": 3.0}, allowed)["status"] == present.COMPLIES


def test_a_row_waiting_on_a_fact_never_asks_nothing_beside_readings_it_doesnt_use(maine):
    """Skeptic on #350's deferral: a part giving the dead end both as no value and as readings (which then aren't
    used: parts.reading_combinations reads only measures with no value given). The walk reaches only that measure,
    which has no card of its own, so the sprinklers (stated yes, it complies) are asked now, never a bare card."""
    rule, allowed = maine
    rule = copy.deepcopy(rule) | {"review_when": [], "check": "corridor_dead_end_length <= 20 or sprinklered_9_7"}
    given = readings_of((15.0, "with_door"), (18.0, "without_door"))
    given["corridor"][0]["measures"] = {"corridor_dead_end_length": None}
    item = item_of(rule, given, DAY_CARE, allowed)
    assert item["status"] == present.REVIEW
    assert "sprinklered_9_7" in asked(item), item["causes"]
