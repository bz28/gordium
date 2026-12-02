"""The coordinator's pin for a room's use read from its function (model_measurement/routes/room_use.py), over every
rule the Building Code checks: a reading never moves a row toward a pass, compared with the room's use not given at
all, nor with the reading stated as the room's use (Gordium: Use marked so). Every reader of a room's use or of the
totals it feeds (the story's storage and day care areas, its dwelling units, a door's side to a corridor, whether a
room may be a corridor, the occupant loads, single-exit and dwelling-unit allowances, Table 1006.3.4(1), 508.2.3) is
reached through the whole check, on the four-unit apartment (a real Revit request) with its rooms' uses taken off and
their functions changed to a restaurant's, an office's and a day care's."""

import copy
import json
import sys

import pytest

from design_checker import egress, panel_data, ui_data
from model_measurement.routes import room_use
from rule_format.rulebook import REPO, Context

sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
import make_ny_build_data as build  # noqa: E402

ALLOWED = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/ithaca_city").allowed()
VALUES = {"use": "multiple_family", "dwelling_units": 4}
# toward a pass: a fail, then a review, then a pass or not applicable (a row that drops out is never kinder than one
# in review only where it is there: rows are compared where both answers have them, and none may go missing)
RANK = {"fail": 0, "needs_review": 1, "pass": 2, "not_applicable": 2}
# each case: the occupancy groups stated, then each apartment's function (its Gordium: Use taken off)
CASES = {
    "apartments": (["R-2"], {}),
    "restaurant": (["A-2", "S-1"], {"L1S": "commercial_kitchen", "L1N": "assembly_unconcentrated",
                                    "L2S": "storage_stock_shipping", "L2N": "accessory_storage_mechanical"}),
    "office": (["B"], {"L1S": "business", "L1N": "concentrated_business", "L2S": "business", "L2N": "mercantile"}),
    "day_care": (["E"], {"L1S": "day_care", "L1N": "classroom", "L2S": "day_care", "L2N": "accessory_storage_mechanical"}),
}


@pytest.fixture(scope="module")
def laws():
    return egress.laws("regulations/jurisdictions/new_york/ithaca_city")


def _case(name):
    groups, functions = CASES[name]
    desc = build.interior_of()
    desc["building"] = {**desc["building"], "occupancy_groups": groups}
    for r in desc["rooms"]:
        if r["id"] in functions:
            r["function"] = functions[r["id"]]
        if r.get("function"):
            r["use"] = None                      # Gordium: Use not marked: the walkthrough's restaurant, round 3
    return desc


def _rows(got) -> dict:
    return {(r["rule"], r.get("id")): r for r in got["rows"]}


def _check(laws, desc):
    return egress.check(laws, copy.deepcopy(desc), VALUES, ALLOWED, ground={"flat": 0.0})


@pytest.mark.parametrize("case", sorted(CASES))
def test_a_use_read_from_a_function_never_moves_a_row_toward_a_pass(case, laws, monkeypatch):
    desc = _case(case)
    read = _check(laws, desc)
    stated = copy.deepcopy(desc)
    for r in stated["rooms"]:
        if room_use.read_use(r):
            r["use"] = room_use.read_use(r)
    as_stated = _check(laws, stated)
    monkeypatch.setattr(room_use, "READ_AS", {})               # no use read: the room's use not given at all
    unread = _check(laws, desc)
    got, none, marked = _rows(read), _rows(unread), _rows(as_stated)
    assert set(none) <= set(got), sorted(set(none) - set(got))[:5]     # no row of the room's use unknown drops out
    for key, row in got.items():
        for other, which in ((none, "no use"), (marked, "stated")):
            if key in other:
                assert RANK[row["outcome"]] <= RANK[other[key]["outcome"]], (case, which, key, row["outcome"],
                                                                             other[key]["outcome"], row.get("reason"))
    # never vacuous: the reading reaches rows, said in the marks' words, and "has no use given" leaves them
    said = [r for r in got.values() if room_use.MARK_USE in json.dumps(r)]
    assert said, case
    assert sum("has no use given" in json.dumps(r) for r in got.values()) < \
        sum("has no use given" in json.dumps(r) for r in none.values()), case


def test_a_reading_said_on_a_door_or_a_count_asks_for_the_rooms_use_mark(laws):
    """Where a door's side to a corridor or a story's dwelling units wait on a room's use read from its function,
    the card is the room mark Gordium: Use (rooms[].use), on the rooms read, with its own headline."""
    desc = _case("restaurant")
    corridor = next(r for r in desc["rooms"] if r["id"] == "L1C")
    corridor["use"] = None                         # a kitchen beside a room of no use: its door's other side unknown
    corridor["function"] = "business"
    got = _check(laws, desc)
    causes = [c for i in got["items"] for c in (i.get("causes") or []) if room_use.MARK_USE in c.get("words", "")]
    assert any("a side of the door" in c["words"] for c in causes)              # a door's side to a corridor
    assert any("may be a corridor" in c["words"] for c in causes)               # a room that may be one
    for c in causes:
        assert c["kind"] == panel_data.MARK and c.get("field") == panel_data.USE_FIELD, c
        assert c["elements"] and all(not e.startswith("L1C (") for e in c["elements"]), c
    assert ui_data.FIELD_HEADLINES[panel_data.USE_FIELD].startswith("Confirm each room's use")
