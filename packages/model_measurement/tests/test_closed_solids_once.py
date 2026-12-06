"""The closed-solid test (measure._unenclosed) is worked out once per exact solid (its name and its faces), never
again for an equal one: one check asks it of every solid three times, and a check after an edit asks it again of
every solid the edit left alone (docs/decisions/2026-12-06_check_speed.md, speed-up 1). Kept answers must never
change one: equal bytes of (name, faces) give the kept answer, anything else is worked out afresh."""
import copy
import hashlib
import json
import pickle
import sys
from pathlib import Path

import pytest

from model_measurement.places.ithaca_city import measure
from rule_format.rulebook import REPO

sys.path.insert(0, str(Path(__file__).parent))
from test_measure import box, prism  # noqa: E402


@pytest.fixture(autouse=True)
def nothing_kept():
    measure._ENCLOSED.clear()
    yield
    measure._ENCLOSED.clear()


@pytest.fixture
def worked(monkeypatch):
    """How many times the test itself was worked out (measure._unenclosed_now)."""
    calls = []
    real = measure._unenclosed_now

    def counted(building):
        calls.append(building.get("name") or building["id"])
        return real(building)
    monkeypatch.setattr(measure, "_unenclosed_now", counted)
    return calls


def walls_only(id="shed", name=None):
    """Four walls and no top: open (open_solid), named in the answer."""
    b = box(0, 0, 10, 10, 0, 8, id)
    b["faces"] = [f for f in b["faces"] if len({p[2] for p in f["points"]}) > 1]
    if name is not None:
        b["name"] = name
    return b


def test_an_equal_solid_is_answered_from_what_was_kept(worked):
    house = box(10, 25, 35, 65)
    assert measure._unenclosed(house) is None
    assert measure._unenclosed(copy.deepcopy(house)) is None      # another object, the same values
    assert worked == ["house"]


def test_the_name_is_part_of_the_key_since_the_answer_says_it(worked):
    a, b = measure._unenclosed(walls_only("shed", "Shed A")), measure._unenclosed(walls_only("shed", "Shed B"))
    assert "Shed A" in a and "Shed B" in b
    assert measure._unenclosed(walls_only("shed2")) != measure._unenclosed(walls_only("shed3"))   # no name: the id
    assert worked == ["Shed A", "Shed B", "shed2", "shed3"]


def test_a_solid_one_bit_different_is_worked_out_afresh(worked):
    house = box(10, 25, 35, 65)
    measure._unenclosed(house)
    moved = copy.deepcopy(house)
    moved["faces"][2]["points"][0][0] = 10.000000000000002          # the next float after 10
    measure._unenclosed(moved)
    signed = copy.deepcopy(house)
    signed["faces"][0]["points"][0][2] = -0.0                       # 0.0 and -0.0 are two keys
    measure._unenclosed(signed)
    as_int = prism([(10, 25), (35, 25), (35, 65), (10, 65)], 0, 30)  # ints, not floats: their own key
    as_float = prism([(10.0, 25.0), (35.0, 25.0), (35.0, 65.0), (10.0, 65.0)], 0.0, 30.0)
    measure._unenclosed(as_int)                                     # equal to the house: kept
    assert len(worked) == 3
    measure._unenclosed(as_float)
    assert len(worked) == 4


def test_a_face_added_or_taken_away_is_worked_out_afresh_and_answered_rightly(worked):
    house = box(0, 0, 10, 10, 0, 8, "shed")
    assert measure._unenclosed(house) is None
    open_one = walls_only("shed")
    assert measure._unenclosed(open_one) is not None            # the top and floor gone: open, never the kept None
    house["faces"].append(copy.deepcopy(house["faces"][0]))   # the same object edited after it was kept
    measure._unenclosed(house)
    assert len(worked) == 3


def test_a_solid_pickle_cant_take_is_worked_out_every_time_and_never_kept(worked):
    class Odd(dict):
        def __reduce__(self):
            raise TypeError("not this one")
    house = box(10, 25, 35, 65)
    house["faces"] = [Odd(f) for f in house["faces"]]
    assert measure._unenclosed(house) is None and measure._unenclosed(house) is None
    assert worked == ["house", "house"] and not measure._ENCLOSED


def test_what_is_kept_is_bounded(monkeypatch, worked):
    monkeypatch.setattr(measure, "_ENCLOSED_MOST", 2)
    for x in range(4):
        measure._unenclosed(box(x, 0, x + 5, 5))
    assert len(measure._ENCLOSED) == 2
    measure._unenclosed(box(0, 0, 5, 5))                       # the oldest was let go: worked out again
    measure._unenclosed(box(3, 0, 8, 5))                       # the newest kept
    assert len(worked) == 5


def test_the_kept_answer_is_the_answer_worked_out_now_for_every_solid_of_europa():
    """Every building of Europa's recorded Revit request (253 solids read): the answer through the memo, cold
    and warm, equals the test worked out directly."""
    site = json.loads((REPO / "test_data/permit_models/365_connecticut/revit_request_as_received.json")
                      .read_text(encoding="utf-8"))["site"]
    solids = [b for b in site["buildings"] if b.get("faces") and not b.get("problems")]
    wanted = [measure._unenclosed_now(b) for b in solids]
    assert [measure._unenclosed(b) for b in solids] == wanted
    assert [measure._unenclosed(copy.deepcopy(b)) for b in solids] == wanted
    assert len(solids) == 253


def test_the_key_is_the_name_and_the_faces_pickled():
    house = box(10, 25, 35, 65)
    measure._unenclosed(house)
    key, = measure._ENCLOSED
    assert key == hashlib.sha256(pickle.dumps(("house", house["faces"]), protocol=pickle.HIGHEST_PROTOCOL)).digest()
