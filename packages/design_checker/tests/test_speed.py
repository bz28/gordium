"""The speed table's own tool (design_checker/speed.py): forget() lets go of every answer kept by a model's geometry,
so its "new model" column is what a warm worker pays the first time it sees a model (review round 1 of the closed-
solids PR: it once let go of the closed-solid test's alone, and the routes' kept answers made new models look
cheap)."""
import importlib
import re

from design_checker import speed


def test_forget_empties_every_answer_kept_by_geometry():
    for module, name in speed.GEOMETRY_KEPT:
        getattr(importlib.import_module(module), name)[("filled by", module, name)] = "kept"
    speed.forget()
    for module, name in speed.GEOMETRY_KEPT:
        assert not getattr(importlib.import_module(module), name), (module, name)


def test_every_geometry_cache_of_the_measuring_is_listed():
    """Each module-level dict the measuring keeps across checks by a model's content is in GEOMETRY_KEPT."""
    listed = set(speed.GEOMETRY_KEPT)
    for module in ("model_measurement.places.ithaca_city.measure", "model_measurement.routes.remote",
                   "model_measurement.routes.paths", "design_checker.egress"):
        m = importlib.import_module(module)
        per_call = {"_PLAN_OF", "_PLANES", "_SKY"}          # cleared by measure() itself, before and after each call
        found = [name for name, value in vars(m).items()
                 if isinstance(value, dict) and re.fullmatch(r"_[A-Z][A-Z_]*", name) and name not in per_call]
        assert found
        for name in found:
            assert (module, name) in listed, (module, name)
