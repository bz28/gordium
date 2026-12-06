"""A U-shaped desk's inside is floor: the room's most remote point lies there, measured (the curved-face PR, #414).

The recorded descriptions (test_data/.../twelve_unit_apartment/c_desk, read in Revit 2027.4) are one room of the
twelve-unit building with a U-shaped reception desk in it, its corridor door made an exit. Main's reader covered the
desk's inside with hulls, so the travel figure read 0.55 ft short; the curved-face PR's reader sends the desk's own
outline, and the most remote sample lies inside the U."""

import json
import math
from pathlib import Path

import model_measurement.routes as routes

HERE = Path(__file__).resolve().parents[3] / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/c_desk"
CENTRE, INNER = (197.0, 65.5), 2.5           # the U's curve: round CENTRE, its inside within INNER, south of the centre


def _travel(name):
    description = json.loads((HERE / name).read_text(encoding="utf-8"))
    story = routes.measure(description)["parts"]["story"][0]
    return story["measures"]["egress_travel_distance"], story["more"]["egress_travel_distance"]["at"]


def _inside_the_u(p):
    return math.dist(p, CENTRE) < INNER and p[1] < CENTRE[1]


def test_the_desks_own_outline_puts_the_most_remote_point_inside_the_u():
    figure, at = _travel("living_104_4_curved_face_pr.json")
    assert _inside_the_u(at), at
    assert abs(figure - 39.185) < 0.01


def test_mains_hulls_hid_the_inside_and_read_the_travel_short():
    figure, at = _travel("living_104_4_main.json")
    assert not _inside_the_u(at), at
    own, _ = _travel("living_104_4_curved_face_pr.json")
    assert own - figure > 0.5                 # 0.55 ft short: a false pass within 6 in of the limit
