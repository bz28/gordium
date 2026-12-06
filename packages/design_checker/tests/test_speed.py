"""The speed table's own tool (design_checker/speed.py): forget() lets go of every answer kept by a model's geometry,
so its "new model" column is what a warm worker pays the first time it sees a model (review round 1 of the closed-
solids PR: it once let go of the closed-solid test's alone, and the routes' kept answers made new models look
cheap)."""
import ast
import importlib
import re

from design_checker import speed
from rule_format.rulebook import REPO


def test_forget_empties_every_answer_kept_by_geometry():
    for module, name in speed.GEOMETRY_KEPT:
        getattr(importlib.import_module(module), name)[("filled by", module, name)] = "kept"
    speed.forget()
    for module, name in speed.GEOMETRY_KEPT:
        assert not getattr(importlib.import_module(module), name), (module, name)


# module-level caches kept by something other than a model's content, each with what it is kept by
NOT_BY_THE_MODEL = {
    ("model_measurement.places.ithaca_city.measure", "_PLAN_OF"): "one measure() call (cleared before and after)",
    ("model_measurement.places.ithaca_city.measure", "_PLANES"): "one measure() call (cleared before and after)",
    ("model_measurement.places.ithaca_city.measure", "_SKY"): "one measure() call (cleared before and after)",
    ("design_checker.check", "_OPTIONS"): "the place's files (their SHA-256s)",
    ("design_checker.contents", "_READ"): "a law's files (size and time)",
    ("design_checker.host_core.streets", "_STREETS"): "the place's street data",
    ("design_checker.present", "_LINES"): "a law's text files (SHA-256)",
    ("design_checker.present", "_CELLS"): "a law's chart files (SHA-256)",
    ("rule_format.check_sets", "_KEPT"): "a law's sections files (size and time)",
    ("rule_format.rulebook", "_KEPT"): "a rulebook's bytes (SHA-256)",
}
PACKAGES = ["model_measurement", "design_checker", "envelope_builder", "rule_format"]


def module_caches() -> set:
    """Every module-level `_NAME = {}`, `dict()` or `OrderedDict()` in the checker's packages, read from the source
    (never imported): (module, name)."""
    found = set()
    for pkg in PACKAGES:
        top = REPO / "packages" / pkg / pkg
        for f in sorted(top.rglob("*.py")):
            module = ".".join((pkg, *f.relative_to(top).with_suffix("").parts)).removesuffix(".__init__")
            for node in ast.parse(f.read_text(encoding="utf-8")).body:
                target, value = ((node.targets[0], node.value) if isinstance(node, ast.Assign) and len(node.targets) == 1
                                 else (node.target, node.value) if isinstance(node, ast.AnnAssign) else (None, None))
                if isinstance(target, ast.Name) and re.fullmatch(r"_[A-Z][A-Z_]*", target.id) and value is not None:
                    text = ast.unparse(value)
                    if text in ("{}", "dict()") or text.endswith("OrderedDict()"):
                        found.add((module, target.id))
    return found


def test_every_module_cache_of_the_checker_is_forgotten_or_kept_by_something_else():
    """A cache added anywhere in the checker's packages must be sorted: kept by a model's content (GEOMETRY_KEPT,
    which forget() lets go of) or by something else (NOT_BY_THE_MODEL, saying what). Review round 2: the guard
    once looked in three modules only."""
    found = module_caches()
    assert ("model_measurement.routes.remote", "_H_SEEN") in found and len(found) > 10
    assert found == set(speed.GEOMETRY_KEPT) | set(NOT_BY_THE_MODEL), found ^ (set(speed.GEOMETRY_KEPT) | set(NOT_BY_THE_MODEL))
