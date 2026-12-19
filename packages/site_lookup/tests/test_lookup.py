"""The address lookup, offline: real recorded answers from the public State and USGS services (fixtures/,
made by capture.py), and synthetic stand-ins for the City and County layers, whose terms don't allow storing
their data: nothing from those layers is in the fixtures or in this file."""

import copy
import datetime as dt
import json
import os
from pathlib import Path

import pytest
import yaml

import sys

from site_lookup import geometry as g
from site_lookup.http import Offline, ServiceError
from site_lookup.adapters.ithaca_city.lookup import lookup
from site_lookup.adapters.ithaca_city.sources import ENDPOINTS

lookup_module = sys.modules["site_lookup.adapters.ithaca_city.lookup"]        # the module (the package exports the function by the same name)

FIX = Path(__file__).parent / "fixtures"
NOW = dt.datetime(2026, 10, 20, 18, 0, tzinfo=dt.timezone.utc)
REPO = Path(__file__).parents[3]
# Stand-ins for the City layers (test values, not the City's):
STAND_IN_ROW_FT = 60                       # every street's right-of-way width
STAND_IN_MAP_EDITED = "2025-01-01"         # the zoning map's last edit (before Ord. 2025-12)
# 106 Ithaca Rd's district from Gordium's own test site (architect-checked, and the May 2026 PDF map), not the
# City's online layer:
STAND_IN_ZONE = yaml.safe_load((REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/model_facts.yaml")
                               .read_text(encoding="utf-8"))["lot_facts"]["zone"]


def load(name: str) -> dict:
    return json.loads((FIX / f"{name}.json").read_text(encoding="utf-8"))


def key_of(url: str) -> str:
    return next(k for k, e in ENDPOINTS.items() if url in (e["url"], e.get("layer")))


class Fake:
    """Answers like the services would. Recorded answers for the public sources (matched on the exact
    request); stand-ins for the City and County layers; any piece can be overridden per test."""

    def __init__(self, fixture: dict, zones=None, historic=(), county=None, offline=False, city_parcels=None,
                 context=None):
        self.fx, self.offline = fixture, offline
        self.zones, self.historic, self.county, self.city_parcels = zones, list(historic), county, city_parcels
        self.context = context or {"answers": []}        # the context map's recorded answers (<name>_context.json)
        self.asked: list[str] = []

    def _recorded(self, key, params):
        want = json.dumps(params, sort_keys=True)
        for a in self.fx["answers"] + self.context["answers"]:
            if a["source"] == key and json.dumps(a["params"], sort_keys=True) == want:
                return a["body"]
        if key == "state_parcels":                   # a point the capture didn't ask about: no parcel there
            return {"features": []}
        raise AssertionError(f"no recorded answer for {key} {want[:200]}")

    def _streets(self):
        bodies = [a["body"] for a in self.fx["answers"] if a["source"] == "state_streets"]
        return bodies[-1]["features"] if bodies else []

    def post(self, url, params):
        key = key_of(url)
        self.asked.append(key)
        if self.offline:
            raise Offline(url)
        if key == "city_roads":                      # stand-in: State centerlines with a test width
            feats = [{"attributes": {"NAME": f["attributes"].get("CompleteStreetName"), "ROW_WIDTH": STAND_IN_ROW_FT},
                      "geometry": f["geometry"]} for f in self._streets()]
            body = {"features": feats}
        elif key == "city_zoning" and url == ENDPOINTS["city_zoning"]["layer"]:
            day = dt.datetime.fromisoformat(STAND_IN_MAP_EDITED).replace(tzinfo=dt.timezone.utc)
            body = {"editingInfo": {"dataLastEditDate": int(day.timestamp() * 1000)}}
        elif key == "city_zoning":
            body = {"features": self.zones if self.zones is not None else [self.square(STAND_IN_ZONE)]}
        elif key == "city_parcels":                  # stand-in: the State parcel there, with no City flags
            body = {"features": self.city_parcels if self.city_parcels is not None else self._state_as_city(params)}
        elif key == "address_points":
            body = {"features": [{"attributes": {}, "geometry": {"x": self.county[0], "y": self.county[1]}}]
                    if self.county else []}
        elif key == "historic_districts":
            body = {"features": [{"attributes": {"DISTRICT": n}} for n in self.historic]}
        elif key == "gorge_zones":
            body = {"features": []}
        else:
            body = self._recorded(key, params)
        return body, json.dumps(body, sort_keys=True).encode()

    def _state_as_city(self, params):
        want = params["geometry"]
        for a in self.fx["answers"]:
            if a["source"] == "state_parcels" and a["params"].get("geometry") == want:
                return [{"attributes": {"SWISPRINTK": f"{f['attributes']['SWIS']}-{f['attributes']['PRINT_KEY']}",
                                        "SWIS": f["attributes"]["SWIS"],
                                        # the City writes YES or NO (test values, not the City's for this parcel)
                                        "HISTPROP": "NO", "ILPCREVIEW": "NO"}, "geometry": f["geometry"]}
                        for f in a["body"].get("features", [])]
        return []

    def square(self, zone, x0=840000, y0=880000, x1=850000, y1=890000):
        return {"attributes": {"ZONE": zone}, "geometry": {"rings": [[[x0, y0], [x1, y0], [x1, y1], [x0, y1], [x0, y0]]]}}


def both(r: dict) -> dict:
    """Each fact with its details beside it (status, reason, where it came from), for asserting on."""
    return {k: {**v, **r["details"][k]} for k, v in r["facts"].items()}


def run(name, **kw):
    fake = Fake(load(name), **kw)
    return lookup(load(name)["address"], fake, NOW), fake


# ---- the three Ithaca Rd lots ---------------------------------------------------------------------------

def test_106_ithaca_rd_end_to_end():
    r, _ = run("106_ithaca_rd")
    f = both(r)
    assert r["status"] == "found" and r["asks"] == []
    assert f["parcel"]["value"] == "500700-84.-2-6"
    lot = f["lot"]["value"]
    assert abs(lot["area_sf"] - 7033.7) < 0.5                  # measured from the EPSG:2261 outline
    assert f["lot"]["source"] == "from tax map" and lot["tolerance_ft"] == 2.0      # → ±2'-0" downstream
    assert "±2 ft" in f["lot"]["source_detail"]
    assert f["street_side"]["value"]["street"] == "ITHACA RD"
    assert abs(f["street_side"]["value"]["frontage_ft"] - 75.8) < 0.2       # the 8-segment curve
    assert f["corner_lot"]["value"] == "no" and f["corner_lot"]["status"] == "suggested"
    ground = f["ground"]["value"]
    assert 734 <= ground["min_ft"] <= 736 and 748 <= ground["max_ft"] <= 750 and ground["kind"] == "existing"
    assert f["zone"]["value"] == "R-1b" and f["zone"]["status"] == "suggested"
    assert f["zone"]["source"] == "suggested by Gordium"
    assert "confirm" in f["zone"]["source_detail"] and STAND_IN_MAP_EDITED in f["zone"]["source_detail"]
    assert "outside the area it rezoned" in f["zone"]["note"]           # Ord. 2025-12 is far from Ithaca Rd
    assert f["overlays"]["value"] == []
    assert all(v["confirmed_by"] is None for v in f.values())   # a lookup never confirms anything


def test_every_fact_has_exactly_the_start_box_shape():
    """{value, source, confirmed_by, date} and nothing else; source is one of the start box's labels. How sure
    the lookup is, and the service it asked, sit beside the fact in details."""
    r, _ = run("106_ithaca_rd")
    assert set(r["facts"]) == set(r["details"])
    for name, v in r["facts"].items():
        assert list(v) == ["value", "source", "confirmed_by", "date"], name
        assert v["source"] in ("from tax map", "suggested by Gordium") and v["date"] == "2026-10-20"
        d = r["details"][name]
        assert d["status"] in ("suggested", "needs_review", "ask") and d["source_url"].startswith("https://")


def test_survey_feet_become_gordiums_feet():
    """EPSG:2261 is in US survey feet (1200/3937 m); Gordium works in international feet (0.3048 m)."""
    assert abs(lookup_module.US_SURVEY_FT - 1.000002) < 1e-7
    r, _ = run("106_ithaca_rd")
    lot = r["facts"]["lot"]["value"]
    ring = g.open_ring(next(a for a in load("106_ithaca_rd")["answers"] if a["source"] == "state_parcels")
                       ["body"]["features"][0]["geometry"]["rings"][0])
    assert lot["area_sf"] == round(g.area(ring) * 1.000004, 1)
    (x0, y0), (lx, ly) = lot["origin_epsg2261_us_survey_ft"], lot["outline_ft"][0]
    assert abs((ring[0][0] - x0) * 1.000002 - lx) < 0.006 and abs((ring[0][1] - y0) * 1.000002 - ly) < 0.006


def test_109_ithaca_rd_is_a_corner_lot_and_asks_for_the_front():
    r, _ = run("109_ithaca_rd")
    f = both(r)
    assert f["corner_lot"]["value"] == "ask" and f["corner_lot"]["status"] == "ask"
    assert f["street_side"]["status"] == "ask" and "MITCHELL ST" in f["corner_lot"]["reason"]
    assert set(f["street_side"]["value"]["streets"]) == {"ITHACA RD", "MITCHELL ST"}
    assert f["street_side"]["value"]["street"] == "ITHACA RD"   # the address's street is offered first
    assert any("two streets" in a for a in r["asks"])


def test_96_ithaca_rd_touches_both_streets():
    """The research's first street test matched only Mitchell St here (a 3 ft margin missed both front lines,
    which sit 4–6 ft beyond half the right-of-way on the tax map). With the 10 ft margin and the parallel test
    it touches both Ithaca Rd and Mitchell St: a corner lot, so Gordium asks."""
    r, _ = run("96_ithaca_rd")
    f = both(r)
    assert set(f["street_side"]["value"]["streets"]) == {"ITHACA RD", "MITCHELL ST"}
    assert f["corner_lot"]["value"] == "ask"


def test_an_address_on_a_street_the_lot_doesnt_touch_needs_review():
    fx = load("106_ithaca_rd")
    for a in fx["answers"]:
        if a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                c["attributes"]["StName"], c["attributes"]["StType"] = "Mitchell", "Street"
    r = lookup(fx["address"], Fake(fx), NOW)
    s = both(r)["street_side"]
    assert s["status"] == "needs_review" and "MITCHELL ST" in s["reason"] and "ITHACA RD" in s["reason"]
    assert any("check the front" in a for a in r["asks"])


def test_side_lines_of_a_shallow_lot_are_not_frontage():
    """A 100 ft wide, 15 ft deep lot on a 50 ft right-of-way: its 15 ft side lines end within reach of the
    street's centerline, but they run across it, not along it, so only the front line is frontage."""
    class Roads:
        records: list = []

        def city_roads_near(self, ring):
            return [{"name": "TEST ST", "row_ft": 50, "paths": [[(-200, -25), (300, -25)]], "source": "city_roads"}]
    facts, asks = {}, []
    lookup_module._streets(Roads(), [(0, 0), (100, 0), (100, 15), (0, 15)], "TEST ST", "2026-10-20", facts, asks)
    v = facts["street_side"]["value"]
    assert v["edges"] == [0] and v["frontage_ft"] == 100.0 and facts["corner_lot"]["value"] == "no"


def test_a_second_road_near_the_lot_that_the_street_match_misses_asks_about_a_corner_lot():
    """Z-27 (2026-12-17): one street found answered "not a corner lot". B St, recorded 40 ft wide, its centreline 31 ft
    from the lot's side line, is past the 20 + 10 ft reach a lot line is matched within; and an unnamed road was
    never matched at all. Any other road within 60 ft of the lot now asks instead; none, and it is still "no"."""
    def roads(*extra):
        class Roads:
            def city_roads_near(self, ring):
                return [{"name": "TEST ST", "row_ft": 60, "paths": [[(-200, -30), (300, -30)]], "source": "city_roads"},
                        *extra]
        return Roads()
    ring = [(0, 0), (100, 0), (100, 150), (0, 150)]
    b_st = {"name": "B ST", "row_ft": 40, "paths": [[(131, -200), (131, 400)]], "source": "city_roads"}
    for extra, name in ((b_st, "B ST"), ({**b_st, "name": None}, "a road with no name")):
        facts, asks = {}, []
        lookup_module._streets(roads(extra), ring, "TEST ST", "2026-12-17", facts, asks)
        assert facts["street_side"]["value"]["street"] == "TEST ST"          # B St isn't matched as frontage
        assert facts["corner_lot"]["value"] == "ask" and facts["corner_lot"]["status"] == "ask", name
        assert name in facts["corner_lot"]["reason"] and any("corner lot" in a for a in asks)
    # another lot and side: a road along the lot's rear on a 90 x 120 ft lot, 45 ft behind it, recorded 30 ft wide
    rear = {"name": "C ALY", "row_ft": 30, "paths": [[(-200, 165), (300, 165)]], "source": "city_roads"}
    facts, asks = {}, []
    lookup_module._streets(roads(rear), [(0, 0), (90, 0), (90, 120), (0, 120)], "TEST ST", "2026-12-17", facts, asks)
    assert facts["corner_lot"]["value"] == "ask" and "C ALY" in facts["corner_lot"]["reason"]
    facts, asks = {}, []
    far = {**b_st, "paths": [[(170, -200), (170, 400)]]}                     # 70 ft off: not near
    lookup_module._streets(roads(far), ring, "TEST ST", "2026-12-17", facts, asks)
    assert facts["corner_lot"]["value"] == "no" and not asks


# ---- refusals and failures ---------------------------------------------------------------------------------

def test_a_town_of_ithaca_address_is_refused():
    r, _ = run("953_danby_rd_town")
    assert r["status"] == "outside_city" and "Town of Ithaca" in r["message"]
    assert "lot" not in both(r)
    # outside the City the State's codes are still checked (state law alone, the address decides): the lookup never
    # says Gordium's rules cover the City only, it says the lot lookup does and points at the Codes tab
    assert "rules cover" not in r["message"] and "Codes tab" in r["message"]


def test_an_address_in_a_town_gordium_has_no_lookup_for_says_so_plainly_never_naming_ithaca():
    """The demo-video filming of Buffalo's 288 Linwood: the Look up said "Gordium looks up lots in the City of Ithaca
    only". Outside the City, at a town the lookup doesn't know, it says there is no lot lookup there and what is
    checked, never naming Ithaca (the Town fixture, its parcel's State code made Buffalo's)."""
    buffalo = json.loads(json.dumps(load("953_danby_rd_town")).replace('"503089"', '"140200"'))
    r = lookup(buffalo["address"], Fake(buffalo), NOW)
    assert r["status"] == "outside_city" and "lot" not in both(r)
    assert r["message"] == ("No lot lookup for this address, and local zoning isn't checked here. "
                            "The Codes tab shows which codes are checked at this address.")


def test_an_unknown_address_is_not_found():
    r, _ = run("not_found")
    assert r["status"] == "not_found" and "draw the lot" in r["message"]


def test_offline_is_a_plain_state_not_a_crash():
    r, _ = run("106_ithaca_rd", offline=True)
    assert r["status"] == "offline" and "by hand" in r["message"]


def test_a_failing_zoning_map_leaves_the_rest_and_asks_for_the_district():
    class NoZoning(Fake):
        def post(self, url, params):
            if key_of(url) == "city_zoning":
                raise Offline(url)
            return super().post(url, params)
    fx = load("106_ithaca_rd")
    r = lookup(fx["address"], NoZoning(fx), NOW)
    assert r["status"] == "found" and both(r)["lot"]["value"]
    assert both(r)["zone"]["status"] == "needs_review" and "choose the district" in both(r)["zone"]["reason"]


def test_the_county_point_far_from_the_state_point_needs_review():
    fx = load("106_ithaca_rd")
    p = next(a for a in fx["answers"] if a["source"] == "geocoder")["body"]["candidates"][0]["location"]
    r = lookup(fx["address"], Fake(fx, county=(p["x"] + 200, p["y"])), NOW)
    assert both(r)["address"]["status"] == "needs_review" and "200 ft apart" in both(r)["address"]["reason"]


def test_a_county_point_close_by_but_on_another_lot_needs_review():
    """Z-25 (2026-12-17): the County point was only compared by distance (more than 50 ft apart), so one 35 ft away
    on the neighbouring lot passed, and the lot (and its zone) was taken from the State point alone. Now the County
    point must fall on the parcel chosen; one on the parcel itself, close by, leaves the address as it was."""
    fx = load("106_ithaca_rd")
    p = next(a for a in fx["answers"] if a["source"] == "geocoder")["body"]["candidates"][0]["location"]
    ring = g.open_ring(next(a for a in fx["answers"] if a["source"] == "state_parcels")["body"]["features"][0]
                       ["geometry"]["rings"][0])
    off = next((p["x"] + dx, p["y"] + dy) for dx, dy in ((35, 0), (-35, 0), (0, 35), (0, -35))
               if not g.inside((p["x"] + dx, p["y"] + dy), ring))
    r = lookup(fx["address"], Fake(fx, county=off), NOW)
    a = both(r)["address"]
    assert a["status"] == "needs_review" and "another lot" in a["reason"]
    assert both(r)["lot"]["status"] == "needs_review" and r.get("place") is None     # the lot may be the wrong one
    on = lookup(fx["address"], Fake(fx, county=(p["x"], p["y"])), NOW)
    assert both(on)["address"]["status"] == "suggested"
    # points already said to be apart (200 ft, on another lot too) doubt the lot once, not twice (PR #519 CI)
    far = lookup(fx["address"], Fake(fx, county=(p["x"] + 200, p["y"])), NOW)
    why = both(far)["address"]["reason"]
    assert "200 ft apart" in why and "another lot" not in why


# ---- zoning ------------------------------------------------------------------------------------------------

def test_a_corner_of_another_district_under_two_percent_still_asks():
    """Z-26 (2026-12-17): a district under 2% of the lot's sample points was dropped unsaid. A 28 x 28 ft triangle of
    R-1a in a corner of a 200 x 200 ft R-1b lot is 1% of it, yet reaches 19.8 ft in: more than the 5 ft the zoning map
    and the tax map can disagree by (MAP_EDGE_FT), so it is kept and the architect picks the zone. A sliver only along
    a lot line (2 ft wide, edge noise) is still dropped."""
    x0, y0 = 700000.0, 860000.0                   # away from any rezoning on file
    ring = [(x0, y0), (x0 + 200, y0), (x0 + 200, y0 + 200), (x0, y0 + 200)]

    class Map:
        def __init__(self, polys):
            self.polys = polys

        def zoning_near(self, ring, pad=0.0):
            return self.polys

        def zoning_last_edited(self):
            return dt.date(2026, 6, 1)
    whole = {"zone": "R-1b", "rings": [[(x0 - 50, y0 - 50), (x0 + 250, y0 - 50), (x0 + 250, y0 + 250), (x0 - 50, y0 + 250)]]}
    corner = {"zone": "R-1a", "rings": [[(x0, y0), (x0 + 28, y0), (x0, y0 + 28)]]}
    facts, asks = {}, []
    lookup_module._zoning(Map([whole, corner]), ring, "TEST ST", facts, asks, "2026-12-17", None)
    assert facts["zone"]["status"] == "ask" and set(facts["zone"]["value"]) == {"R-1a", "R-1b"}
    assert any("R-1b and R-1a" in a for a in asks)
    # another lot shape and district: a 60 x 250 ft lot turned 30 degrees, a 20 x 20 ft square of R-2a at its far end
    import math as _m
    c, s_ = _m.cos(_m.radians(30)), _m.sin(_m.radians(30))
    turn = lambda x, y: (x0 + x * c - y * s_, y0 + x * s_ + y * c)
    long_ring = [turn(0, 0), turn(60, 0), turn(60, 250), turn(0, 250)]
    big = {"zone": "R-3a", "rings": [[turn(-50, -50), turn(110, -50), turn(110, 300), turn(-50, 300)]]}
    square = {"zone": "R-2a", "rings": [[turn(40, 230), turn(60, 230), turn(60, 250), turn(40, 250)]]}
    facts, asks = {}, []
    lookup_module._zoning(Map([big, square]), long_ring, "TEST ST", facts, asks, "2026-12-17", None)
    assert facts["zone"]["status"] == "ask" and set(facts["zone"]["value"]) == {"R-3a", "R-2a"}
    strip = {"zone": "R-1a", "rings": [[(x0, y0), (x0 + 200, y0), (x0 + 200, y0 + 2), (x0, y0 + 2)]]}
    facts, asks = {}, []
    lookup_module._zoning(Map([whole, strip]), ring, "TEST ST", facts, asks, "2026-12-17", None)
    assert facts["zone"]["value"] == "R-1b" and facts["zone"]["status"] == "suggested"


def test_a_lot_in_two_zones_asks_which_applies():
    fx = load("106_ithaca_rd")
    ring = g.open_ring(next(a for a in fx["answers"] if a["source"] == "state_parcels")["body"]["features"][0]["geometry"]["rings"][0])
    cx = g.centroid(ring)[0]
    f = Fake(fx)
    f.zones = [f.square("R-1b", 840000, 880000, cx, 890000), f.square("R-2a", cx, 880000, 850000, 890000)]
    r = lookup(fx["address"], f, NOW)
    z = both(r)["zone"]
    assert z["status"] == "ask" and set(z["value"]) == {"R-1b", "R-2a"}
    assert any("R-1b and R-2a" in a or "R-2a and R-1b" in a for a in r["asks"])


def test_a_lot_partly_off_the_zoning_map_needs_review():
    fx = load("106_ithaca_rd")
    ring = g.open_ring(next(a for a in fx["answers"] if a["source"] == "state_parcels")["body"]["features"][0]["geometry"]["rings"][0])
    cx = g.centroid(ring)[0]
    f = Fake(fx)
    f.zones = [f.square("R-1b", 840000, 880000, cx, 890000)]       # only the lot's west half is mapped
    z = both(lookup(fx["address"], f, NOW))["zone"]
    assert z["value"] == "R-1b" and z["status"] == "needs_review" and "of this lot is on the City's zoning map" in z["reason"]


def test_a_point_found_only_along_the_street_makes_the_lot_doubtful():
    """The geocoder's along-the-street guess can land on the neighbour's lot: the lot and parcel it picked
    need review too, not only the address."""
    fx = load("106_ithaca_rd")
    for a in fx["answers"]:
        if a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                c["attributes"]["Addr_type"] = "StreetAddress"
    f = both(lookup(fx["address"], Fake(fx), NOW))
    assert f["address"]["status"] == "needs_review"
    assert f["lot"]["status"] == "needs_review" and f["parcel"]["status"] == "needs_review"
    assert "wrong lot" in f["lot"]["reason"]
    # ... and it never places the lot in the City (review of 000e13026: a doubtful point may be a Town lot's)
    assert "place" not in lookup(fx["address"], Fake(fx), NOW)


def test_only_a_sure_address_point_places_the_lot_in_the_city():
    """Ben, 2026-12-08: the City's own parcel map places a lot in the City, and only at a point the lookup is sure
    of. Review of 000e13026: a doubtful point (another match unplaced, the County's point 200 ft away) still did."""
    fx = load("106_ithaca_rd")
    assert lookup(fx["address"], Fake(fx), NOW)["place"] == "regulations/jurisdictions/new_york/ithaca_city"
    p = next(a for a in fx["answers"] if a["source"] == "geocoder")["body"]["candidates"][0]["location"]
    far = lookup(fx["address"], Fake(fx, county=(p["x"] + 200, p["y"])), NOW)
    assert far["status"] == "found" and "place" not in far


def test_a_malformed_answer_is_an_error_state_not_a_crash():
    fx = load("106_ithaca_rd")
    for a in fx["answers"]:
        if a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                del c["location"]
    r = lookup(fx["address"], Fake(fx), NOW)
    assert r["status"] == "error" and "by hand" in r["message"]


def test_a_lot_on_a_street_rezoned_after_the_map_needs_review():
    fx = load("106_ithaca_rd")
    for a in fx["answers"]:
        if a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                c["attributes"].update(StPreDir="S", StName="Cayuga", StType="Street")
    r = lookup(fx["address"], Fake(fx), NOW)
    z = both(r)["zone"]
    assert z["status"] == "needs_review" and "Ord. 2025-12" in z["reason"] and "S CAYUGA ST" in z["reason"]


def test_an_amendment_checked_on_the_map_is_cleared(monkeypatch):
    """map_shows_since is set by hand once someone has seen the rezoning on the online map."""
    monkeypatch.setattr(lookup_module, "AMENDMENTS", [{"ordinance": "old", "title": "x", "adopted": "2020-01-01",
                                                       "map_shows_since": "2020-06-01", "streets": ["ITHACA RD"]}])
    r, _ = run("106_ithaca_rd")
    assert both(r)["zone"]["status"] == "suggested"


def test_a_later_map_edit_alone_never_clears_an_amendment(monkeypatch):
    """Any edit moves the layer's edit date, drawn rezoning or not: a map edited after the ordinance still
    flags lots in its area until someone has checked (map_shows_since)."""
    monkeypatch.setattr(sys.modules[__name__], "STAND_IN_MAP_EDITED", "2026-01-01")
    x0, y0, x1, y1 = g.bounds(ring_of(load("106_ithaca_rd")), 50)
    monkeypatch.setattr(lookup_module, "AMENDMENTS", [{"ordinance": "T", "title": "test", "adopted": "2025-11-19",
                                                       "area_epsg2261": [x0, y0, x1, y1], "streets": []}])
    z = both(run("106_ithaca_rd")[0])["zone"]
    assert z["status"] == "needs_review" and "isn't confirmed to be on the City's online map" in z["reason"]


def test_overlays_found_need_review():
    r, _ = run("106_ithaca_rd", historic=["East Hill"])
    o = both(r)["overlays"]
    assert o["status"] == "needs_review" and o["value"] == ["Historic district: East Hill"]


# ---- what a project keeps ------------------------------------------------------------------------------------

def test_the_snapshot_keeps_no_city_data_and_fingerprints_every_source():
    r, fake = run("106_ithaca_rd")
    s = r["snapshot"]
    assert s["facts"]["zone"]["value"].startswith("(used live, not stored")
    assert s["facts"]["overlays"]["value"].startswith("(used live, not stored")
    assert s["facts"]["lot"]["value"]["area_sf"] == both(r)["lot"]["value"]["area_sf"]
    assert len(s["sources"]) == len(fake.asked)
    for rec in s["sources"]:
        assert len(rec["sha256"]) == 64 and rec["url"].startswith("https://") and "body" not in rec
    assert len(s["fingerprint"]) == 64
    assert "R-1b" not in json.dumps(s)                  # the City's zone is nowhere in what's kept


def test_the_same_answers_give_the_same_snapshot():
    a, _ = run("106_ithaca_rd")
    b, _ = run("106_ithaca_rd")
    assert a["snapshot"]["fingerprint"] == b["snapshot"]["fingerprint"]


def test_areas_are_never_read_from_a_service():
    src = "".join(p.read_text(encoding="utf-8") for p in (Path(__file__).parents[1] / "site_lookup").rglob("*.py"))
    assert "Shape__Area" not in src and "CALCACRES" not in src
    assert "outSR" in src                                # every geometry is asked for in EPSG:2261


def test_fixtures_hold_no_personal_or_city_data():
    for p in FIX.glob("*.json"):
        text = p.read_text(encoding="utf-8")
        for word in ("OWNER", "MAIL_ADDR", "PRIMARY_OWNER"):
            assert word not in text, (p.name, word)
        for a in json.loads(text)["answers"]:
            assert ENDPOINTS[a["source"]]["store"] == "raw", (p.name, a["source"])


@pytest.mark.skipif(not os.environ.get("GORDIUM_LIVE"), reason="asks the live services; run with GORDIUM_LIVE=1")
def test_live_106_ithaca_rd():
    from site_lookup.http import Http
    r = lookup("106 Ithaca Rd, Ithaca, NY 14850", Http())
    assert r["status"] == "found" and both(r)["parcel"]["value"] == "500700-84.-2-6"
    assert both(r)["zone"]["value"] == "R-1b"


# ---- review round 1: incomplete evidence is never "suggested" ------------------------------------------------

class Failing(Fake):
    """A Fake where the listed sources fail (ServiceError)."""

    def __init__(self, fixture, failing=(), **kw):
        super().__init__(fixture, **kw)
        self.failing = set(failing)

    def post(self, url, params):
        if key_of(url) in self.failing:
            raise ServiceError(url)
        return super().post(url, params)


def ring_of(fx: dict):
    return g.open_ring(next(a for a in fx["answers"] if a["source"] == "state_parcels")["body"]["features"][0]
                       ["geometry"]["rings"][0])


def test_a_second_match_that_couldnt_be_placed_makes_the_chosen_one_doubtful():
    fx = load("106_ithaca_rd")
    geo = next(a for a in fx["answers"] if a["source"] == "geocoder")["body"]
    other = copy.deepcopy(geo["candidates"][0])
    other["location"]["x"] += 3000                       # 106 on another street: its parcel query finds nothing
    other["address"] = "106 Elsewhere Rd, Ithaca, NY, 14850"
    geo["candidates"].append(other)
    f = both(lookup(fx["address"], Fake(fx), NOW))
    assert f["address"]["status"] == "needs_review" and "106 Elsewhere Rd" in f["address"]["reason"]
    assert f["lot"]["status"] == "needs_review" and f["parcel"]["status"] == "needs_review"


def test_missing_elevation_samples_need_review():
    fx = load("106_ithaca_rd")
    body = next(a for a in fx["answers"] if a["source"] == "elevation")["body"]
    total = len(body["samples"])
    body["samples"] = body["samples"][-1:]               # only the centre came back
    gr = both(lookup(fx["address"], Fake(fx), NOW))["ground"]
    assert gr["status"] == "needs_review" and f"missing at {total - 1} of {total} points" in gr["reason"]


def test_unknown_road_widths_never_give_a_confident_interior_lot():
    """The State streets fallback has no widths: a 50 ft right-of-way is assumed, which can miss a wider
    second street, so the street side needs review and the corner lot is asked."""
    fx = load("106_ithaca_rd")
    f = both(lookup(fx["address"], Failing(fx, ["city_roads"]), NOW))
    assert f["street_side"]["value"]["street"] == "ITHACA RD"
    assert f["street_side"]["status"] == "needs_review" and "widths weren't available" in f["street_side"]["reason"]
    assert f["corner_lot"]["value"] == "ask" and f["corner_lot"]["status"] == "ask"


def test_a_city_road_without_a_width_near_the_lot_makes_the_streets_doubtful(monkeypatch):
    monkeypatch.setattr(sys.modules[__name__], "STAND_IN_ROW_FT", None)
    f = both(run("106_ithaca_rd")[0])
    assert f["street_side"]["status"] == "needs_review" and f["corner_lot"]["value"] == "ask"


@pytest.mark.parametrize("city", ["fails", "another parcel"])
def test_city_flags_that_couldnt_be_checked_need_review(city):
    fx = load("106_ithaca_rd")
    if city == "fails":
        fake = Failing(fx, ["city_parcels"])
    else:
        fake = Fake(fx, city_parcels=[{"attributes": {"SWISPRINTK": "500700-1.-1-1", "SWIS": "500700"},
                                       "geometry": {"rings": [[[0, 0], [1, 0], [1, 1], [0, 0]]]}}])
    o = both(lookup(fx["address"], fake, NOW))["overlays"]
    assert o["status"] == "needs_review" and any("couldn't check" in v and "Historic property" in v for v in o["value"])


def test_a_two_zone_ask_survives_an_amendment_hit():
    fx = load("106_ithaca_rd")
    for a in fx["answers"]:
        if a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                c["attributes"].update(StPreDir="S", StName="Cayuga", StType="Street")
    cx = g.centroid(ring_of(fx))[0]
    f = Fake(fx)
    f.zones = [f.square("R-1b", 840000, 880000, cx, 890000), f.square("R-2a", cx, 880000, 850000, 890000)]
    z = both(lookup(fx["address"], f, NOW))["zone"]
    assert z["status"] == "ask" and "pick the zone" in z["reason"] and "Ord. 2025-12" in z["reason"]


# ---- the Southside amendment, by area ------------------------------------------------------------------------

def _dot(x, y):
    return [(x - 1, y - 1), (x + 1, y - 1), (x + 1, y + 1), (x - 1, y + 1)]


def test_the_southside_area_covers_its_streets_and_not_ithaca_rd():
    """Points from the NYS Geocoder: Southside lots are in Ord. 2025-12's area whatever street they're on
    (S Plain St isn't named in its text); 106 Ithaca Rd, on East Hill, isn't."""
    a = next(a for a in lookup_module.AMENDMENTS if a["ordinance"] == "2025-12")
    reaches = lookup_module._amendment_reaches
    assert reaches(a, _dot(841738, 886359), {"S PLAIN ST"})          # S Plain St & Wood St
    assert reaches(a, _dot(843068, 887666), {"S CAYUGA ST"})         # 315 S Cayuga St
    assert reaches(a, _dot(841753, 886005), {"PARK ST"})             # Park St & S Plain St
    assert reaches(a, ring_of(load("106_ithaca_rd")), {"ITHACA RD"}) == ""


def test_a_lot_in_an_amendments_area_needs_review_whatever_its_street(monkeypatch):
    x0, y0, x1, y1 = g.bounds(ring_of(load("106_ithaca_rd")), 50)
    monkeypatch.setattr(lookup_module, "AMENDMENTS", [{"ordinance": "T", "title": "test", "adopted": "2025-11-19",
                                                       "area_epsg2261": [x0, y0, x1, y1], "streets": []}])
    z = both(run("106_ithaca_rd")[0])["zone"]
    assert z["status"] == "needs_review" and "in or near the area it rezoned" in z["reason"]


def test_an_amendment_without_an_area_makes_every_city_lot_need_review(monkeypatch):
    monkeypatch.setattr(lookup_module, "AMENDMENTS", [{"ordinance": "T", "title": "test", "adopted": "2025-11-19",
                                                       "streets": ["S PLAIN ST"]}])
    z = both(run("106_ithaca_rd")[0])["zone"]
    assert z["status"] == "needs_review" and "boundary isn't recorded" in z["reason"]


# ---- licensing: what is kept follows endpoints.yaml ------------------------------------------------------------

def _numbers_only(v) -> bool:
    def num(n):
        return isinstance(n, (int, float)) and not isinstance(n, bool)
    return num(v) or (isinstance(v, list) and all(num(n) for n in v))


ON_THE_LOT = ("street_side", "corner_lot", "ground", "zone", "overlays")    # worked out on the lot's outline


def check_snapshot(r: dict) -> None:
    """Every kept fact obeys the strictest store policy of every source it was worked out from: none keeps no
    value and no reason; derived keeps numbers Gordium computed only (no outline, position or words); answer
    bodies are never kept. Not trusted from each fact's own source_keys: a fact worked out on the lot's outline
    counts the lot's own source (the parcel layer that gave the outline) here, whatever it lists."""
    s = r["snapshot"]
    lot_layers = s["details"]["lot"]["source_keys"] if "lot" in s["details"] else []
    for k, v in s["facts"].items():
        d = s["details"][k]
        keys = list(d["source_keys"]) + (lot_layers if k in ON_THE_LOT else [])
        store = lookup_module.strictest(keys)
        if store == "derived" and isinstance(v["value"], dict):
            assert all(_numbers_only(n) for n in v["value"].values()), k
            assert not {"outline_ft", "origin_epsg2261_us_survey_ft"} & set(v["value"]), k
        elif store != "raw":
            assert v["value"] in (None, lookup_module.USED_LIVE), k
        if store != "raw":
            assert "reason" not in d and "note" not in d, k
    assert all("body" not in rec for rec in s["sources"])


def test_snapshots_keep_only_what_each_source_allows():
    scenarios = [Fake(load("106_ithaca_rd")), Fake(load("109_ithaca_rd")), Fake(load("96_ithaca_rd")),
                 Failing(load("106_ithaca_rd"), ["state_parcels"]), Failing(load("106_ithaca_rd"), ["city_roads"])]
    for fake in scenarios:
        r = lookup(fake.fx["address"], fake, NOW)
        assert r["status"] == "found"
        check_snapshot(r)
        assert STAND_IN_ZONE not in json.dumps(r["snapshot"])


def test_a_city_parcel_outline_is_never_kept():
    """With the State parcels down the lot comes from the City's layer (store: derived): the project keeps its
    area and side lengths, never its outline or position."""
    fx = load("106_ithaca_rd")
    r = lookup(fx["address"], Failing(fx, ["state_parcels"]), NOW)
    assert both(r)["lot"]["source_keys"] == ["city_parcels"] and both(r)["lot"]["value"]["outline_ft"]
    kept = r["snapshot"]["facts"]["lot"]["value"]
    assert set(kept) == {"area_sf", "edge_lengths_ft", "tolerance_ft"}
    assert r["snapshot"]["facts"]["parcel"]["value"] == lookup_module.USED_LIVE


def test_fixtures_hold_only_what_endpoints_yaml_allows():
    """Fixtures keep answers from store: raw sources and nothing else: no block of values from the City or
    County layers (their stand-ins are synthetic, in this file)."""
    for p in FIX.glob("*.json"):
        d = json.loads(p.read_text(encoding="utf-8"))
        assert set(d) <= {"address", "captured", "flood_captured", "answers", "live_status", "trimmed"}, (p.name, set(d))
        for a in d["answers"]:
            assert ENDPOINTS[a["source"]]["store"] == "raw", (p.name, a["source"])


# ---- review round 2 ---------------------------------------------------------------------------------------

def test_capture_records_what_the_fake_replays():
    """Re-capturing must give fixtures the tests can use: the City-roads stand-in is built from NYS Streets,
    which the lookup itself only asks when the City's roads fail, so capture() asks for them, with exactly the
    request the lookup's fallback makes."""
    import importlib.util
    spec = importlib.util.spec_from_file_location("capture", FIX / "capture.py")
    capture = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(capture)
    fx = load("106_ithaca_rd")
    got = capture.capture(fx["address"], Fake(fx))             # the City's roads answer, as they do live
    streets = [a for a in got["answers"] if a["source"] == "state_streets"]

    class Asked:
        def post(self, url, params):
            self.params = params
            return {"features": []}, b"{}"
    asked = Asked()
    lookup_module.Fetcher(asked).state_streets_near(ring_of(fx))
    assert streets and json.dumps(streets[-1]["params"], sort_keys=True) == json.dumps(asked.params, sort_keys=True)
    assert all(ENDPOINTS[a["source"]]["store"] == "raw" for a in got["answers"])
    # FEMA's answers are kept (federal data, store: raw) exactly as the lookup asked them: a re-capture replays
    assert [a["params"] for a in got["answers"] if a["source"].startswith("fema_")] == \
        [a["params"] for a in fx["answers"] if a["source"].startswith("fema_")]


def test_every_doubt_about_the_address_is_kept():
    """Reasons add up: a second match with no parcel and a far County point are both said, on the address and
    on the lot it picked."""
    fx = load("106_ithaca_rd")
    geo = next(a for a in fx["answers"] if a["source"] == "geocoder")["body"]
    p = geo["candidates"][0]["location"]
    other = copy.deepcopy(geo["candidates"][0])
    other["location"]["x"] += 3000
    other["address"] = "106 Elsewhere Rd, Ithaca, NY, 14850"
    geo["candidates"].append(other)
    f = both(lookup(fx["address"], Fake(fx, county=(p["x"] + 200, p["y"])), NOW))
    for name in ("address", "lot", "parcel"):
        assert "106 Elsewhere Rd" in f[name]["reason"] and "200 ft apart" in f[name]["reason"], name


def test_status_changes_only_through_escalate():
    """The rule 'the strongest status wins, reasons add up' holds only if nothing sets a status around it."""
    import inspect
    import re
    src = inspect.getsource(lookup_module)
    esc = inspect.getsource(lookup_module.escalate)
    rest = src.replace(esc, "").replace(inspect.getsource(lookup_module.snapshot), "")   # snapshot copies, never decides
    assert esc.count('f["status"] = status') == 1
    assert not re.search(r"""\[["']status["']\]\s*=[^=]""", rest)
    assert not re.search(r"""\b\w+_(status|reason)\b\s*(,\s*\w+\s*)?=[^=]""", rest)
    assert not re.search(r"""\[["']reason["']\]\s*=[^=]""", rest)


def test_the_snapshot_keeps_nothing_worked_out_from_a_city_or_county_answer():
    """A County distance in the address's reason, the zoning map's edit date in the zone's description: each
    came from a source that may not be kept, so neither is in the snapshot (the State's address is)."""
    fx = load("106_ithaca_rd")
    p = next(a for a in fx["answers"] if a["source"] == "geocoder")["body"]["candidates"][0]["location"]
    r = lookup(fx["address"], Fake(fx, county=(p["x"] + 200, p["y"])), NOW)
    assert "200 ft apart" in both(r)["address"]["reason"]
    kept = json.dumps(r["snapshot"])
    assert "200 ft apart" not in kept and STAND_IN_MAP_EDITED not in kept and STAND_IN_ZONE not in kept
    assert r["snapshot"]["facts"]["address"]["value"] == both(r)["address"]["value"]
    assert r["snapshot"]["details"]["address"]["status"] == "needs_review"
    check_snapshot(r)


def test_the_docs_describe_what_the_code_does():
    methods = (REPO / "docs/methods.md").read_text(encoding="utf-8")
    readme = (Path(__file__).parents[1] / "README.md").read_text(encoding="utf-8")
    assert "matched by street name" not in methods and "padded box" in methods
    assert "50 ft assumed, noted" not in readme and "source_keys" in readme and "map_shows_since" in readme


# ---- review round 3 ---------------------------------------------------------------------------------------

def test_a_lookup_that_stops_half_way_keeps_nothing_from_the_city_outline():
    """The reviewer's reproduction: the State parcels down (the lot comes from the City's layer, store:
    derived) and a malformed zoning answer stops the lookup after the ground. The ground's points are offsets
    of the City outline's corners: they count the City's source from the moment they exist, so they're not kept."""
    fx = load("106_ithaca_rd")
    # (a polygon whose rings aren't a list: one with no attributes is now a "couldn't check" answer, not a stop)
    fake = Failing(fx, ["state_parcels"], zones=[{"attributes": {"ZONE": "R-1b"}, "geometry": {"rings": 5}}])
    r = lookup(fx["address"], fake, NOW)
    assert r["status"] == "error"
    assert "city_parcels" in r["snapshot"]["details"]["ground"]["source_keys"]
    assert "points" not in r["snapshot"]["facts"]["ground"]["value"]
    check_snapshot(r)


@pytest.mark.parametrize("doubt", ["along the street", "several pieces"])
def test_every_fact_on_a_doubtful_lot_is_doubtful(doubt):
    """A lot that may be the wrong one (an address found only along the street), or a parcel in several pieces
    (measured on its largest): the street side, corner lot, ground, zone and overlays were all worked out on it,
    so none of them is 'suggested'."""
    fx = load("106_ithaca_rd")
    for a in fx["answers"]:
        if doubt == "along the street" and a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                c["attributes"]["Addr_type"] = "StreetAddress"
        if doubt == "several pieces" and a["source"] == "state_parcels":
            for feat in a["body"].get("features", []):
                feat["geometry"]["rings"].append([[0, 0], [10, 0], [10, 10], [0, 10], [0, 0]])
    f = both(lookup(fx["address"], Fake(fx), NOW))
    words = "may be the wrong one" if doubt == "along the street" else "largest piece"
    for name in ON_THE_LOT:
        assert f[name]["status"] != "suggested" and words in f[name]["reason"], name


# ---- names: how the City's layers write a district or a street (names.yaml, exact tables) -------------------
# The names below are the ones the live layers gave on 2026-10-27 (names only: no geometry or other attribute).

def test_the_city_maps_r_u_is_the_rulebooks_ru():
    """614 University Ave: the City's map writes R-U (as §325-4 does); the zoning chart and the rulebook write RU.
    Before names.yaml the start box found no rulebook for "R-U" and set no district."""
    r, _ = run("106_ithaca_rd", zones=[Fake.square(None, "R-U")])
    z = both(r)["zone"]
    assert z["value"] == "RU" and z["status"] == "suggested"
    assert "R-U" in z["note"] and "§325-4" in z["note"]
    assert "R-U" not in json.dumps(r["snapshot"]) and "RU" not in json.dumps(r["snapshot"]["facts"]["zone"])


@pytest.mark.parametrize("code", ["B-2b", "I-1", "R-1A", "B-1A", "CBD-60 ", "CBD60", "RU ", "R U"])
def test_a_district_code_gordium_doesnt_know_needs_review(code):
    """Another district (B-2b, I-1, both on the City's map, with no rulebook) or a code that only looks like one
    Gordium has (R-1A, B-1A, 'CBD-60 ', 'CBD60', 'RU ', 'R U'): never matched by likeness, shown as the map gives it,
    needs review."""
    r, _ = run("106_ithaca_rd", zones=[Fake.square(None, code)])
    z = both(r)["zone"]
    assert z["value"] == code and z["status"] == "needs_review" and "isn't one of the districts Gordium has rules" in z["reason"]


def test_every_district_with_a_rulebook_as_written_is_used_as_is():
    for code in ["R-1a", "R-1b", "R-2a", "R-2b", "R-2c", "R-3a", "R-3aa", "R-3b", "B-1a", "B-1b", "B-2a", "B-2d", "B-4",
                 "B-5", "CBD-50", "CBD-60", "CBD-85", "CBD-100", "CBD-120", "CBD-140"]:
        r, _ = run("106_ithaca_rd", zones=[Fake.square(None, code)])
        z = both(r)["zone"]
        assert z["value"] == code and z["status"] == "suggested" and "map writes" not in (z.get("note") or ""), code


def test_a_lot_in_r_u_and_another_district_asks_between_ru_and_it():
    fx = load("106_ithaca_rd")
    ring = g.open_ring(next(a for a in fx["answers"] if a["source"] == "state_parcels")["body"]["features"][0]["geometry"]["rings"][0])
    cx = g.centroid(ring)[0]
    f = Fake(fx, zones=[Fake.square(None, "R-U", 840000, 880000, cx, 890000),
                        Fake.square(None, "R-3b", cx, 880000, 850000, 890000)])
    r = lookup(fx["address"], f, NOW)
    z = both(r)["zone"]
    assert z["status"] == "ask" and set(z["value"]) == {"RU", "R-3b"}


def test_the_residential_districts_are_the_zoning_charts_columns():
    """names.yaml's residential districts are exactly the chart's residential columns (p.3, in order), written as
    the rulebooks write them (R-1A's file is R-1a.yaml); every alias names one of them."""
    from site_lookup.adapters.ithaca_city.sources import NAMES
    d = NAMES["districts"]
    cells = REPO / "regulations/jurisdictions/new_york/ithaca_city/2_extracted_text/zoning_charts_2026-04.cells.jsonl"
    page3 = next(r for r in map(json.loads, cells.read_text(encoding="utf-8").splitlines()) if r.get("page") == 3
                 and "columns" in r)
    assert [n.upper() for n in d["residential"]] == [c["name"] for c in page3["columns"]][:9]
    import re
    assert all(re.fullmatch(r"R-\d[a-z]*|RU", n) for n in d["residential"])      # the rulebooks' spelling
    assert (REPO / "regulations/jurisdictions/new_york/ithaca_city/5_zoning_rules/R-1b.yaml").is_file()
    assert all(a["district"] in d["residential"] for a in d["aliases"].values())


def test_the_commercial_districts_are_the_rulebooks_and_the_bulk_charts_columns():
    """names.yaml's commercial districts are the B columns of the commercial bulk chart (p.5, in order), written as
    the rulebooks write them, and each has its rulebook (B-2C, on the use chart only, has none)."""
    from site_lookup.adapters.ithaca_city.sources import NAMES
    d = NAMES["districts"]
    j = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    cells = j / "2_extracted_text/zoning_charts_2026-04.cells.jsonl"
    page5 = next(r for r in map(json.loads, cells.read_text(encoding="utf-8").splitlines()) if r.get("page") == 5
                 and "columns" in r)
    assert [n.upper() for n in d["commercial"]] == [c["name"] for c in page5["columns"] if c["name"].startswith("B-")]
    assert all((j / f"5_zoning_rules/{n}.yaml").is_file() for n in d["commercial"])


def test_the_central_business_districts_are_the_cbd_columns_heading_and_each_has_a_rulebook():
    """names.yaml's central business districts are the ones the chart's one CBD column names ("CBD-50, -60, -85, -100,
    -120, -140", p.5), as jurisdiction.yaml's shared column spells them, each with its rulebook."""
    from rule_format.place import place
    from site_lookup.adapters.ithaca_city.sources import NAMES
    j = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    assert NAMES["districts"]["central_business"] == place(j).shared_columns["Central Business"]
    assert all((j / f"5_zoning_rules/{n}.yaml").is_file() for n in NAMES["districts"]["central_business"])


def test_cbd_52_on_the_citys_map_is_never_read_as_another_district_and_says_why():
    """The City's online map codes six West State Street blocks CBD-52, which no chart column and no §325-4 entry
    has: shown as the map gives it, needs review, with the reason (an open question for the City), never CBD-50 or a
    52 ft CBD."""
    from site_lookup.adapters.ithaca_city.sources import NAMES, district
    assert district("CBD-52") == ("CBD-52", "unresolved")
    assert not (REPO / "regulations/jurisdictions/new_york/ithaca_city/5_zoning_rules/CBD-52.yaml").exists()
    r, _ = run("106_ithaca_rd", zones=[Fake.square(None, "CBD-52")])
    z = both(r)["zone"]
    assert z["value"] == "CBD-52" and z["status"] == "needs_review"
    assert "§325-4" in z["reason"] and "open question for the City zoning office" in z["reason"]
    assert "CBD-52" not in NAMES["districts"]["central_business"]


@pytest.mark.parametrize("first", [True, False])
def test_an_overlay_drawn_over_a_district_goes_to_the_overlays_and_needs_review(first):
    """The City's map draws the South Hill Overlay District over R-2a (and others) and returns the two in no set
    order: whichever comes first, the district is R-2a and the overlay is found (it bars a second primary
    structure, §325-8E(1)): never R-2a with nothing else said, never SHOD taken for the district."""
    zones = [Fake.square(None, "R-2a"), Fake.square(None, "SHOD")]
    r, _ = run("106_ithaca_rd", zones=zones if first else zones[::-1])
    f = both(r)
    assert f["zone"]["value"] == "R-2a"
    assert f["overlays"]["status"] == "needs_review"
    assert any("South Hill Overlay District (SHOD)" in o for o in f["overlays"]["value"])


def test_a_lot_under_an_overlay_only_isnt_on_the_map():
    r, _ = run("106_ithaca_rd", zones=[Fake.square(None, "SLAUOZ")])
    f = both(r)
    assert f["zone"]["value"] is None and f["zone"]["status"] == "needs_review"
    assert any("(SLAUOZ)" in o for o in f["overlays"]["value"])


def test_two_base_districts_drawn_over_each_other_ask():
    """B-1a and B-2b overlap on the City's map: both count, so Gordium asks (and B-2b has no rulebook: needs
    review too)."""
    r, _ = run("106_ithaca_rd", zones=[Fake.square(None, "B-1a"), Fake.square(None, "B-2b")])
    z = both(r)["zone"]
    assert z["status"] == "ask" and set(z["value"]) == {"B-1a", "B-2b"}
    assert "gives B-2b, which isn't one of the districts Gordium has rules" in z["reason"]


def test_a_city_road_named_for_two_streets_is_the_addresss_street():
    """The City's road layer names East State Street "E STATE ST / M.L.K. JR ST": an address on E State St
    facing it gave "The address is on E STATE ST, but the lot only touches E STATE ST M L K JR ST" (needs review)
    before names.yaml. Here 106 Ithaca Rd's lot stands in, its road and address renamed."""
    fx = load("106_ithaca_rd")
    for a in fx["answers"]:
        if a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                c["attributes"].update(StPreDir="E", StName="State", StType="St")
        if a["source"] == "state_streets":
            for f in a["body"]["features"]:
                if f["attributes"].get("CompleteStreetName") == "Ithaca Road":
                    f["attributes"]["CompleteStreetName"] = "E STATE ST / M.L.K. JR ST"
    r = lookup(fx["address"], Fake(fx), NOW)
    s = both(r)["street_side"]
    assert s["value"]["street"] == "E STATE ST" and s["status"] == "suggested", s.get("reason")


@pytest.mark.parametrize("raw,street", [("W STATE ST/ M. L. K. JR ST", "W STATE ST"),
                                        ("W CLINTON ST EB LANE", "W CLINTON ST"), ("N MEADOW ST SB", "N MEADOW ST"),
                                        ("W BUFFALO ST BRIDGE", "W BUFFALO ST"), ("Ithaca Road", "ITHACA RD")])
def test_city_road_names_read_as_the_address_writes_them(raw, street):
    from site_lookup.adapters.ithaca_city.sources import road_name
    assert road_name(raw) == street


@pytest.mark.parametrize("raw", ["E STATE ST /M.L.K. JR ST", "e state st / m.l.k. jr st", "MLK JR ST"])
def test_a_road_name_not_in_the_table_is_never_matched_by_likeness(raw):
    from site_lookup.adapters.ithaca_city.sources import road_name
    assert road_name(raw) != "E STATE ST"


def test_two_districts_over_the_same_half_of_a_lot_leave_the_other_half_unmapped():
    """Overlapping polygons are each counted, so their shares add up past what is mapped: here two districts lie
    over the same west half, and the lot is still only half on the map (needs review), not 'all of it'."""
    fx = load("106_ithaca_rd")
    ring = g.open_ring(next(a for a in fx["answers"] if a["source"] == "state_parcels")["body"]["features"][0]["geometry"]["rings"][0])
    cx = g.centroid(ring)[0]
    f = Fake(fx, zones=[Fake.square(None, "R-2a", 840000, 880000, cx, 890000),
                        Fake.square(None, "B-1a", 840000, 880000, cx, 890000)])
    z = both(lookup(fx["address"], f, NOW))["zone"]
    assert "of this lot is on the City's zoning map" in z["reason"]


def test_the_city_parcels_own_overlay_record_needs_review():
    """The City's parcel record names its overlays (OverlayZone, e.g. SHOD), not only SecZones: read too, so an
    overlay the map's polygons miss is still found."""
    class WithOverlay(Fake):
        def _state_as_city(self, params):
            return [dict(f, attributes=dict(f["attributes"], OverlayZone="SHOD")) for f in super()._state_as_city(params)]
    fx = load("106_ithaca_rd")
    o = both(lookup(fx["address"], WithOverlay(fx), NOW))["overlays"]
    assert o["status"] == "needs_review" and "Overlay zones on the parcel: SHOD" in o["value"]


def test_overlays_the_zoning_map_couldnt_be_asked_for_need_review():
    """The zoning map is one of the overlays row's sources (SHOD...): when it doesn't answer, the overlays row says
    they couldn't be checked (needs review), never 'none found'."""
    fx = load("106_ithaca_rd")
    o = both(lookup(fx["address"], Failing(fx, ["city_zoning"]), NOW))["overlays"]
    assert o["status"] == "needs_review" and any("South Hill Overlay District (SHOD)" in v and "Adult Use Overlay Zone"
                                                 in v and "couldn't check" in v for v in o["value"])


# ---- FEMA's flood maps (recorded answers: federal data, storable) ------------------------------------------------

class Flood(Fake):
    """A Fake whose FEMA answers are replaced: `zones` the zones touching the lot, `inside` the zones it lies wholly
    inside (None: as recorded), `pending`/`preliminary` whether a new map covers it, `down` the FEMA sources that
    don't answer (`timeout`: Offline, as a timeout is)."""

    def __init__(self, fixture, zones=None, inside=None, pending=False, preliminary=False, down=(), timeout=(), **kw):
        super().__init__(fixture, **kw)
        self.flood = {"zones": zones, "inside": inside, "fema_pending": pending, "fema_preliminary": preliminary}
        self.down, self.timeout = set(down), set(timeout)

    def post(self, url, params):
        key = key_of(url)
        if key in self.down:
            raise ServiceError(url)
        if key in self.timeout:
            raise Offline(f"{url}: timed out")
        if key == "fema_flood":
            want = self.flood["inside" if params["spatialRel"] == "esriSpatialRelWithin" else "zones"]
            if want is not None:
                body = {"features": [{"attributes": {"FLD_ZONE": z, "ZONE_SUBTY": s, "SFHA_TF": t}} for z, s, t in want]}
                return body, json.dumps(body).encode()
        if key in ("fema_pending", "fema_preliminary") and self.flood[key]:
            body = {"features": [{"attributes": {"OBJECTID": 1}}]}
            return body, json.dumps(body).encode()
        return super().post(url, params)


MINIMAL = ("X", "AREA OF MINIMAL FLOOD HAZARD", "F")


def flood(**kw):
    fx = load("106_ithaca_rd")
    return both(lookup(fx["address"], Flood(fx, **kw), NOW))["overlays"]


def test_106_ithaca_rd_is_in_zone_x_unshaded_and_no_overlay_is_found():
    """106 Ithaca Rd, as FEMA answered on 2026-11-11: Zone X, area of minimal flood hazard, the whole lot inside it,
    no pending or preliminary map. With no City overlay either, the overlays fact is the one positive "none"."""
    r, fake = run("106_ithaca_rd")
    o = both(r)["overlays"]
    assert o["value"] == [] and o["status"] == "suggested" and "reason" not in o
    assert [k for k in fake.asked if k.startswith("fema_")] == ["fema_flood", "fema_flood", "fema_pending",
                                                                "fema_preliminary"]
    assert {"fema_flood", "fema_pending", "fema_preliminary"} <= set(o["source_keys"])


def test_601_hancock_st_is_in_zone_ae_and_needs_review():
    """601 Hancock St, as FEMA answered on 2026-11-11: Zone AE, a Special Flood Hazard Area."""
    r, fake = run("601_hancock_st")
    o = both(r)["overlays"]
    assert r["status"] == "found" and o["status"] == "needs_review"
    assert "FEMA flood zone: Zone AE (Special Flood Hazard Area: the 1% annual chance flood)" in o["value"]
    assert fake.asked.count("fema_flood") == 1          # found: nothing more to ask


@pytest.mark.parametrize("zone, words", [
    (("AE", "FLOODWAY", "T"), "Zone AE, floodway (Special Flood Hazard Area"),
    (("A", None, "T"), "Zone A (Special Flood Hazard Area"),
    (("VE", None, "T"), "Zone VE (Special Flood Hazard Area"),
    (("X", "0.2 PCT ANNUAL CHANCE FLOOD HAZARD", "F"), "Zone X, 0.2 pct annual chance flood hazard (moderate"),
    (("X", "1 PCT DEPTH LESS THAN 1 FOOT", "F"), "Zone X, 1 pct depth less than 1 foot (moderate"),
    (("D", None, "F"), "Zone D (possible but undetermined flood hazard)"),
    (("X", "AREA OF MINIMAL FLOOD HAZARD", "T"), "Zone X, area of minimal flood hazard (Special"),   # not exactly X
    (("X", None, "F"), "Zone X (outside the Special Flood Hazard Area"),                                                         # no subtype
    (("X", "A NEW KIND", "F"), "Zone X, a new kind (outside the Special Flood Hazard Area"),   # never called moderate
    (("OPEN WATER", None, "F"), "Zone OPEN WATER"),
])
def test_every_zone_but_x_unshaded_is_found_and_needs_review(zone, words):
    o = flood(zones=[zone], inside=[zone])
    assert o["status"] == "needs_review" and any(words in v for v in o["value"]), o["value"]


def test_a_lot_partly_in_a_flood_zone_counts():
    """Any part of the lot (or 2 ft around it) in a flood zone counts, however small: FEMA names both zones."""
    o = flood(zones=[MINIMAL, ("AE", None, "T")], inside=[])
    assert o["status"] == "needs_review" and any("Zone AE" in v for v in o["value"])


def test_the_lot_is_asked_about_with_the_tax_maps_tolerance_around_it():
    r, fake = run("106_ithaca_rd")
    asked = [a["params"] for a in load("106_ithaca_rd")["answers"] if a["source"].startswith("fema_")]
    assert asked and all(p["distance"] == 2.0 and p["units"] == "esriSRUnit_Foot" for p in asked)


@pytest.mark.parametrize("kw, words", [
    ({"zones": []}, "couldn't tell (FEMA's flood map shows no zone here)"),
    ({"zones": [MINIMAL], "inside": []}, "couldn't tell (the lot isn't wholly inside one area"),   # two areas
    ({"zones": [MINIMAL, MINIMAL], "inside": [("X", "0.2 PCT ANNUAL CHANCE FLOOD HAZARD", "F")]}, "couldn't tell"),
    ({"pending": True}, "couldn't tell (a pending new FEMA flood map covers this lot)"),
    ({"preliminary": True}, "couldn't tell (a preliminary new FEMA flood map covers this lot)"),
    ({"down": ["fema_flood"]}, "couldn't check (FEMA's flood map didn't answer)"),
    ({"timeout": ["fema_flood"]}, "couldn't check (FEMA's flood map didn't answer)"),
    ({"down": ["fema_pending"]}, "couldn't check"),
    ({"timeout": ["fema_preliminary"]}, "couldn't check"),
])
def test_a_flood_answer_that_cant_be_told_needs_review(kw, words):
    """FEMA down, a timeout, no zone, a lot straddling two areas, a new map on the way: never "none" (principle 4)."""
    o = flood(**kw)
    assert o["status"] == "needs_review" and any(words in v for v in o["value"]), o["value"]


def test_a_failing_flood_map_leaves_the_rest_of_the_lookup():
    fx = load("106_ithaca_rd")
    r = lookup(fx["address"], Flood(fx, down=["fema_flood", "fema_pending", "fema_preliminary"]), NOW)
    f = both(r)
    assert r["status"] == "found" and f["zone"]["value"] == "R-1b" and f["lot"]["status"] == "suggested"
    assert f["overlays"]["status"] == "needs_review"


class OddFema(Fake):
    """FEMA answers 200 with something that isn't a feature list."""

    def post(self, url, params):
        if key_of(url) == "fema_flood":
            return ["not", "features"], b"[]"
        return super().post(url, params)


def test_an_odd_flood_answer_is_couldnt_check_never_a_lost_lookup():
    fx = load("106_ithaca_rd")
    r = lookup(fx["address"], OddFema(fx), NOW)
    assert r["status"] == "found"
    o = both(r)["overlays"]
    assert o["status"] == "needs_review" and any("couldn't check" in v for v in o["value"])


def test_a_doubtful_lot_never_says_no_overlays():
    """A lot that may be the wrong one: even with every map saying none, the overlays fact needs review."""
    fx = copy.deepcopy(load("106_ithaca_rd"))
    for a in fx["answers"]:
        if a["source"] == "geocoder":
            for c in a["body"]["candidates"]:
                c["attributes"]["Addr_type"] = "StreetAddress"
    o = both(lookup(fx["address"], Fake(fx), NOW))["overlays"]
    assert o["value"] == [] and o["status"] == "needs_review"


# ---- review round 1: every other overlay source, now that "none" leaves the row out ----------------------------

def _overlays(fake_cls=Fake, **kw):
    fx = load("106_ithaca_rd")
    return both(lookup(fx["address"], fake_cls(fx, **kw), NOW))["overlays"]


def test_a_lot_the_zoning_map_doesnt_cover_is_never_no_overlay():
    o = _overlays(zones=[])
    assert o["status"] == "needs_review" and any("couldn't check this lot (the map doesn't cover it)" in v
                                                 for v in o["value"])


def test_a_lot_half_off_the_zoning_map_is_never_no_overlay():
    x0, y0, x1, y1 = g.bounds(ring_of(load("106_ithaca_rd")))
    half = Fake(load("106_ithaca_rd")).square("R-1b", x0 - 50, y0 - 50, (x0 + x1) / 2, y1 + 50)
    o = _overlays(zones=[half])
    assert o["status"] == "needs_review" and any("couldn't check all of this lot" in v for v in o["value"])


def test_the_zoning_map_missing_only_a_sliver_along_a_lot_line_is_edge_noise():
    """The zoning and tax maps are drawn separately and disagree by a few feet along lot lines: a district drawn
    1 ft short of one side still covers the lot (106 Ithaca Rd's own map misses up to 2.3 ft, read 2026-11-11)."""
    x0, y0, x1, y1 = g.bounds(ring_of(load("106_ithaca_rd")))
    short = Fake(load("106_ithaca_rd")).square("R-1b", x0 + 1, y0 - 50, x1 + 50, y1 + 50)
    o = _overlays(zones=[short])
    assert o["value"] == [] and o["status"] == "suggested"


def test_a_thin_strip_of_an_overlay_counts_however_little_of_the_lot_it_covers():
    """SHOD drawn as a 1 ft strip along one side (under 2% of the lot, between grid points), or 1.5 ft outside it."""
    fx = load("106_ithaca_rd")
    x0, y0, x1, y1 = g.bounds(ring_of(fx))
    base = Fake(fx).square(STAND_IN_ZONE)
    for strip in ((x1 - 1, y0 - 10, x1 + 0.0, y1 + 10), (x1 + 1.5, y0 - 10, x1 + 3, y1 + 10)):
        shod = Fake(fx).square("SHOD", *strip)
        o = _overlays(zones=[base, shod])
        assert o["status"] == "needs_review" and any("(SHOD) on the City's zoning map" in v for v in o["value"]), strip


def test_a_historic_area_with_no_name_still_counts():
    o = _overlays(historic=[None])
    assert o["status"] == "needs_review" and "Historic district: no name given" in o["value"]


def test_historic_and_gorge_maps_are_asked_with_the_tax_maps_tolerance():
    class Asking(Fake):
        def post(self, url, params):
            if key_of(url) in ("historic_districts", "gorge_zones"):
                assert params["distance"] == 2.0 and params["units"] == "esriSRUnit_Foot"
            return super().post(url, params)
    assert _overlays(Asking)["value"] == []


class Featureless(Fake):
    """One source answers 200 with no feature list."""

    def __init__(self, fixture, odd=(), **kw):
        super().__init__(fixture, **kw)
        self.odd = set(odd)

    def post(self, url, params):
        if key_of(url) in self.odd:
            return {"objectIdFieldName": "OBJECTID"}, b"{}"
        return super().post(url, params)


@pytest.mark.parametrize("odd, words", [
    ("historic_districts", "Historic district: couldn't check"), ("gorge_zones", "Gorge protection zone: couldn't check"),
    ("fema_pending", "FEMA flood zone: couldn't check"), ("fema_preliminary", "FEMA flood zone: couldn't check"),
])
def test_an_answer_without_a_feature_list_is_never_none(odd, words):
    o = _overlays(Featureless, odd=[odd])
    assert o["status"] == "needs_review" and any(v.startswith(words) for v in o["value"]), o["value"]


@pytest.mark.parametrize("flags, words", [
    ({"ILPCREVIEW": "NR"}, "Landmarks Preservation Commission review: the City's parcel record says 'NR'"),
    ({"ILPCREVIEW": "chk"}, "Landmarks Preservation Commission review: the City's parcel record says 'chk'"),
    ({"HISTPROP": None}, "Historic property: the City's parcel record doesn't say"),
    ({"HISTPROP": "yes"}, "Historic property"),
])
def test_a_parcel_flag_other_than_no_is_said_and_needs_review(flags, words):
    """The City's values (read 2026-11-11): HISTPROP YES 726, NO 4,714, none 3; ILPCREVIEW YES 667, NO 4,718, NR 57,
    chk 1. Only NO is none."""
    fx = load("106_ithaca_rd")
    parcel = Fake(fx)._state_as_city({"geometry": next(a for a in fx["answers"] if a["source"] == "state_parcels")
                                      ["params"]["geometry"]})
    for p in parcel:
        p["attributes"].update(flags)
    o = _overlays(city_parcels=parcel)
    assert o["status"] == "needs_review" and words in o["value"], o["value"]


def test_the_zoning_map_is_asked_for_2_ft_around_the_lot():
    class Asking(Fake):
        def post(self, url, params):
            if key_of(url) == "city_zoning" and url != ENDPOINTS["city_zoning"]["layer"]:
                self.box = [float(v) for v in params["geometry"].split(",")]
            return super().post(url, params)
    fx = load("106_ithaca_rd")
    fake = Asking(fx)
    lookup(fx["address"], fake, NOW)
    x0, y0, x1, y1 = g.bounds(ring_of(fx))
    assert fake.box == pytest.approx([x0 - 2, y0 - 2, x1 + 2, y1 + 2])


def test_a_code_the_map_draws_on_the_lot_that_gordium_doesnt_know_is_never_no_overlay():
    """An overlay names.yaml doesn't list yet would read as a district: a thin strip of it inside the lot (under the
    2% a district needs) still keeps the overlays doubtful."""
    fx = load("106_ithaca_rd")
    x0, y0, x1, y1 = g.bounds(ring_of(fx))
    cx = (x0 + x1) / 2
    new = Fake(fx).square("NEW-OVERLAY", cx, y0 - 10, cx + 1, y1 + 10)
    o = _overlays(zones=[Fake(fx).square(STAND_IN_ZONE), new])
    assert o["status"] == "needs_review" and any("NEW-OVERLAY drawn on this lot" in v for v in o["value"]), o["value"]
    # a neighbouring district's edge a foot over the lot line is edge noise, not a code on the lot
    edge = Fake(fx).square("B-2a", x1 - 1, y0 - 10, x1 + 50, y1 + 10)
    assert _overlays(zones=[Fake(fx).square(STAND_IN_ZONE), edge])["value"] == []


@pytest.mark.parametrize("answer", [{"features": [{"attributes": {"ZONE": "SHOD"}}]},
                                    {"features": [], "exceededTransferLimit": True}])
def test_an_incomplete_zoning_answer_is_never_no_overlay(answer):
    """A polygon without its outline, or an answer cut short: the map can't vouch for none."""
    class Cut(Fake):
        def post(self, url, params):
            if key_of(url) == "city_zoning" and url != ENDPOINTS["city_zoning"]["layer"]:
                return answer, b"{}"
            return super().post(url, params)
    o = _overlays(Cut)
    assert o["status"] == "needs_review" and any("couldn't check" in v for v in o["value"]), o["value"]


def test_a_rezoning_the_map_may_not_show_keeps_the_overlays_doubtful(monkeypatch):
    """An adopted ordinance not confirmed on the online map, reaching this lot: the map's "no overlay here" is the
    same map's, so it can't vouch for none (review round 3). Outside the ordinance's area, nothing changes."""
    x0, y0, x1, y1 = g.bounds(ring_of(load("106_ithaca_rd")))
    monkeypatch.setattr(lookup_module, "AMENDMENTS", [{"ordinance": "T", "title": "test", "adopted": "2025-11-19",
                                                       "area_epsg2261": [x0, y0, x1, y1], "streets": []}])
    o = _overlays()
    assert o["status"] == "needs_review" and any("Ord. T may have changed this lot's map" in v for v in o["value"])
    monkeypatch.setattr(lookup_module, "AMENDMENTS", [{"ordinance": "T", "title": "test", "adopted": "2025-11-19",
                                                       "area_epsg2261": [0, 0, 1, 1], "streets": []}])
    assert _overlays()["value"] == []
