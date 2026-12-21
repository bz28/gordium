"""The Building Code's escape openings (egress._escape_openings, BCNYS 1031.2): a blank escape mark on a window of a
room marked not sleeping is moot only where the model states the building has no basement (GOD-94). 1031.2 asks
escape openings of "Basements and sleeping rooms below the fourth story above grade plane" (gov.ny.building.2025.pdf
p.360), no habitable attic or sleeping loft (the house code's R319.1 names those). Expected values by hand from 1031.2."""

import pytest

from design_checker import egress

ROOM = {"floor": [[0, 0], [60, 0], [60, 60], [0, 60]], "floor_elevation": 0, "ceiling_height": 96}


def building(claims):
    d = {"format": "gordium.interior/1", "units": "in",
         "rooms": [{"id": "b", "name": "Bedroom", "sleeping": True, **ROOM},
                   {"id": "k", "name": "Kitchen", "sleeping": False,
                    **{**ROOM, "floor": [[70, 0], [130, 0], [130, 60], [70, 60]]}}],
         "openings": [{"id": "w", "name": "Window", "room": "b", "escape": True, "operation": "casement",
                       "frame": {"left": 0, "right": 30, "bottom": 20, "top": 60}, "ground_outside": 0},
                      {"id": "kw", "name": "Kitchen window", "room": "k", "operation": "casement"}],
         "doors": []}
    if claims is not None:
        d["has_none"] = claims
    return d


TICK = {"kind": "basement", "source": "the architect's tick"}


def test_a_stated_no_basement_sets_the_kitchen_windows_blank_mark_aside_with_1031_2s_words():
    got = egress._escape_openings(building([TICK]))
    aside = [a for a in got["set_aside"] if a.get("kind") == "emergency_escape_opening"]
    assert [a["id"] for a in aside] == ["kw"]
    assert "1031.2" in aside[0]["why"] and "basements" in aside[0]["why"]


@pytest.mark.parametrize("claims", [None, [dict(TICK, reading=True)],
                                    [{"kind": "habitable_attic", "source": "tick"},
                                     {"kind": "sleeping_loft", "source": "tick"}]])
def test_without_a_stated_no_basement_the_blank_mark_is_never_set_aside(claims):
    """No claim, a reading to confirm, or every claim but the basement's: the kitchen may be a basement room."""
    got = egress._escape_openings(building(claims))
    assert not [a for a in got["set_aside"] if a.get("kind") == "emergency_escape_opening"]
