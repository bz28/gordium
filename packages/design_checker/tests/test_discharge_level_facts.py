"""The facts the routes read where a stair discharges through the level of exit discharge (BCNYS 1028.2,
model_measurement routes/discharge_level.py): passed from the check, the sprinkler systems as they count and the stated
construction, never a fact not stated."""
from design_checker import egress


def test_the_routes_get_the_sprinklers_as_they_count_and_the_stated_construction():
    interior = {"building": {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13",
                             "discharge_level_separated_below": True}}
    got = egress._route_facts(interior, {})
    assert got["sprinklered_903_3_1_1"] is True and got["discharge_level_separated_below"] is True
    assert "discharge_vestibule_fire_partition" not in got                      # not stated: not known
    r13 = egress._route_facts({"building": {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r"}}, {})
    assert r13.get("sprinklered_903_3_1_2") is not True                         # its limits not stated: not counted
    assert egress._route_facts(None, {"discharge_vestibule_fire_partition": True}) == {
        "discharge_vestibule_fire_partition": True}                             # a fact sent in the check's values
