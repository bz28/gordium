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
        kept = getattr(importlib.import_module(module), name)
        if hasattr(kept, "cache_clear"):          # a function kept by functools.lru_cache: one answer kept
            kept("filled by the test")
            assert kept.cache_info().currsize, (module, name)
        else:
            kept[("filled by", module, name)] = "kept"
    speed.forget()
    for module, name in speed.GEOMETRY_KEPT:
        kept = getattr(importlib.import_module(module), name)
        assert not (kept.cache_info().currsize if hasattr(kept, "cache_clear") else kept), (module, name)


def test_an_asks_why_is_forgotten_with_the_model():
    """An ask's why names the model's rooms and doors ({room}, {name} in routes/stops.py), so the route reason found
    for it is kept by the model's content and let go before a "new model" run (focused review of #518: it was listed
    as kept by the route reasons' table, so the new-model column reused it)."""
    assert ("design_checker.blockers", "stop_of") in speed.GEOMETRY_KEPT


# module-level caches kept by something other than a model's content, each with what it is kept by
NOT_BY_THE_MODEL = {
    ("model_measurement.places.ithaca_city.measure", "_PLAN_OF"): "one measure() call (cleared before and after)",
    ("model_measurement.places.ithaca_city.measure", "_PLANES"): "one measure() call (cleared before and after)",
    ("model_measurement.places.ithaca_city.measure", "_SKY"): "one measure() call (cleared before and after)",
    ("design_checker.check", "_OPTIONS"): "the place's files (their SHA-256s)",
    ("design_checker.contents", "_READ"): "a law's files (size and time)",
    ("design_checker.host_core.streets", "_STREETS"): "the place's street data",
    ("design_checker.present", "_LINES"): "a law's text files (SHA-256)",
    ("design_checker.egress", "_WORDS"): "a law's loaded rules (the very list, by identity; 8 at most)",
    ("design_checker.egress", "_READINGS"): "a law's loaded rules (the very list, by identity; 8 at most)",
    ("design_checker.present", "_CELLS"): "a law's chart files (SHA-256)",
    ("design_checker.setup_facts", "_SEEN"): "one settling_detail() call (cleared at its start)",
    ("rule_format.check_sets", "_KEPT"): "a law's sections files (size and time)",
    ("rule_format.rulebook", "_KEPT"): "a rulebook's bytes (SHA-256)",
    # functions kept by functools.lru_cache
    ("model_measurement.interpretations", "_law"): "the place's interpretations file",
    ("design_checker.code_scope", "use_names"): "the place",
    ("design_checker.existing_work", "house_tightened"): "nothing (the house code's rules, read once)",
    ("design_checker.existing_work", "house_own"): "nothing (the house code's rules, read once)",
    ("design_checker.existing_work", "house_turns_unless"): "nothing (the house code's rules, read once)",
    ("design_checker.existing_work", "house_turns"): "nothing (the house code's rules, read once)",
    ("design_checker.existing_work", "chapter_10"): "nothing (the Building Code's chapter 10, read once)",
    ("design_checker.existing_work", "tightened"): "nothing (the Existing Building Code's rules, read once)",
    ("design_checker.present", "law_question_keys"): "nothing (the laws' open questions, read once)",
    ("design_checker.present", "tag_pattern"): "nothing (made from law_question_keys)",
    ("rule_format.formula", "parse"): "a formula's text",
    ("rule_format.formula", "_names"): "a formula's text",
    ("rule_format.formula", "_fixed"): "a formula's text",
    ("rule_format.formula", "_typed"): "a formula's text and the kinds of the measures it names",
    ("rule_format.formula", "_compiled"): "a formula's text",
    ("rule_format.formula", "_result_kept"): "an operator's rule and its operands' kinds",
    ("rule_format.formula", "_exact_number"): "a number's type and value",
    ("rule_format.place", "_compiled"): "a place's settings",
    ("rule_format.place", "_read"): "a place's settings file",
}
PACKAGES = ["model_measurement", "design_checker", "envelope_builder", "rule_format"]


def module_caches() -> set:
    """Every module-level cache in the checker's packages, read from the source (never imported): (module, name) of
    each name holding an empty dict or OrderedDict, and of each function kept by functools' lru_cache or cache."""
    found = set()
    for pkg in PACKAGES:
        top = REPO / "packages" / pkg / pkg
        for f in sorted(top.rglob("*.py")):
            module = ".".join((pkg, *f.relative_to(top).with_suffix("").parts)).removesuffix(".__init__")
            found |= {(module, name) for name in caches_in(f.read_text(encoding="utf-8"))}
    return found


def caches_in(source: str) -> set:
    found = set()
    for node in ast.parse(source).body:
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            if any(re.search(r"\b(lru_cache|cache)\b", ast.unparse(d)) for d in node.decorator_list):
                found.add(node.name)
            continue
        target, value = ((node.targets[0], node.value) if isinstance(node, ast.Assign) and len(node.targets) == 1
                         else (node.target, node.value) if isinstance(node, ast.AnnAssign) else (None, None))
        if isinstance(target, ast.Name) and value is not None:
            text = ast.unparse(value)
            if text in ("{}", "dict()") or text.endswith("OrderedDict()"):
                found.add(target.id)
    return found


def test_the_scan_finds_each_way_a_cache_is_written():
    """Review round 3: lru_cache functions, and dicts of any name, are caches too."""
    source = ("import functools\nfrom functools import lru_cache, cache\n_A = {}\n_seen2: dict = {}\nx = dict()\n"
              "_K = __import__('collections').OrderedDict()\n@functools.lru_cache(maxsize=4)\ndef f(a): pass\n"
              "@lru_cache\ndef g(a): pass\n@cache\ndef h(a): pass\ndef plain(a): pass\nFULL = {1: 2}\n")
    assert caches_in(source) == {"_A", "_seen2", "x", "_K", "f", "g", "h"}


def test_every_module_cache_of_the_checker_is_forgotten_or_kept_by_something_else():
    """A cache added anywhere in the checker's packages must be sorted: kept by a model's content (GEOMETRY_KEPT,
    which forget() lets go of) or by something else (NOT_BY_THE_MODEL, saying what). Review round 2: the guard
    once looked in three modules only."""
    found = module_caches()
    assert ("model_measurement.routes.remote", "_H_SEEN") in found and len(found) > 10
    assert found == set(speed.GEOMETRY_KEPT) | set(NOT_BY_THE_MODEL), found ^ (set(speed.GEOMETRY_KEPT) | set(NOT_BY_THE_MODEL))
