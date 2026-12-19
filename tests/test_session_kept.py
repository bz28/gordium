"""tests/session_kept.py: work kept once per worker by its exact inputs, for tests only. Each promise its docstring
makes, pinned: never stale, never shared, never kept under a stand-in, and set against a fresh working out the first
time it is handed out again."""

import pytest

import session_kept
from design_checker import egress


@pytest.fixture
def clean(tmp_path):
    """This module stands in for code (its source names MonkeyPatch and mock), so each test here says, as conftest would for a
    test that can't, that it may keep; and leaves nothing kept behind."""
    plain = tmp_path / "test_plain.py"
    plain.write_text("def test_x():\n    pass\n", encoding="utf-8")
    saved = session_kept._KEPT.copy(), set(session_kept._CHECKED), dict(session_kept._SEEN)
    session_kept._SEEN.clear()                  # a fresh first look: whatever ran before on this worker aside
    session_kept.baseline()
    session_kept.starting([], str(plain))
    yield
    session_kept.ending()
    session_kept._SEEN.clear()
    session_kept._SEEN.update(saved[2])
    session_kept._KEPT.clear()
    session_kept._KEPT.update(saved[0])
    session_kept._CHECKED.clear()
    session_kept._CHECKED.update(saved[1])


class Counted:
    """A deterministic function that counts its calls and answers with something a caller could change."""

    def __init__(self):
        self.calls = 0

    def __call__(self, x, *, scale=1):
        self.calls += 1
        return {"x": [x * scale], "calls_do_not_show": True}


def _counted():
    f = Counted()
    f.__module__, f.__qualname__ = __name__, f"Counted_{id(f)}"
    return f


def test_the_same_inputs_are_worked_out_once_checked_once_then_handed_out(clean):
    f = _counted()
    assert session_kept.kept(f, 2) == {"x": [2], "calls_do_not_show": True} and f.calls == 1
    assert session_kept.kept(f, 2) == {"x": [2], "calls_do_not_show": True} and f.calls == 2    # set against fresh
    for _ in range(3):
        assert session_kept.kept(f, 2)["x"] == [2]
    assert f.calls == 2


def test_different_inputs_to_the_bit_or_the_type_are_worked_out_afresh(clean):
    f = _counted()
    session_kept.kept(f, 2)
    session_kept.kept(f, 2.0)                     # 2.0 is not 2
    session_kept.kept(f, 2, scale=3)
    session_kept.kept(f, 2.0000000001)
    assert f.calls == 4


def test_each_caller_gets_its_own_copy(clean):
    f = _counted()
    got = session_kept.kept(f, 5)
    got["x"].append("changed")
    got["new"] = 1
    again = session_kept.kept(f, 5)
    assert again == {"x": [5], "calls_do_not_show": True}
    again["x"].clear()
    assert session_kept.kept(f, 5)["x"] == [5]


def test_a_kept_answer_that_differs_from_a_fresh_one_fails_the_test(clean):
    answers = iter([{"v": 1}, {"v": 2}])

    def drifting():
        return next(answers)
    session_kept.kept(drifting)
    with pytest.raises(AssertionError, match="differs from a fresh one"):
        session_kept.kept(drifting)


def test_a_test_that_asks_for_monkeypatch_keeps_nothing(tmp_path):
    plain = tmp_path / "test_plain.py"
    plain.write_text("def test_x():\n    pass\n", encoding="utf-8")
    session_kept.starting(["monkeypatch", "tmp_path"], str(plain))
    try:
        f = _counted()
        session_kept.kept(f, 1)
        session_kept.kept(f, 1)
        assert f.calls == 2 and not session_kept.keeping()
    finally:
        session_kept.ending()


@pytest.mark.parametrize("source", ["with pytest.MonkeyPatch.context() as m:", "from unittest import mock",
                                    "with patch('x.y'):", "patch.object(a, 'b', c)"])
def test_a_module_whose_source_may_stand_in_for_code_keeps_nothing(tmp_path, source):
    path = tmp_path / "test_standing_in.py"
    path.write_text(f"def test_x():\n    {source}\n", encoding="utf-8")
    session_kept.starting([], str(path))
    try:
        assert not session_kept.keeping()
    finally:
        session_kept.ending()


def test_a_checker_function_stood_in_for_keeps_nothing_until_it_is_put_back(clean):
    """A fixture that assigned a stand-in (as a module fixture may, without monkeypatch): seen by identity."""
    session_kept.baseline()
    assert session_kept.keeping()
    real = egress.measure_routes
    try:
        egress.measure_routes = lambda *a, **k: {}
        assert not session_kept.keeping()
        f = _counted()
        session_kept.kept(f, 1)
        session_kept.kept(f, 1)
        assert f.calls == 2
        egress.measure_routes = object()          # not even a function: still seen
        assert not session_kept.keeping()
    finally:
        egress.measure_routes = real
    assert session_kept.keeping()


def test_nothing_is_kept_between_tests():
    """Module and session fixtures run between tests: there nothing is kept (conftest's ending)."""
    session_kept.ending()
    assert not session_kept.keeping()


def test_a_working_out_that_changes_its_inputs_is_never_kept(clean):
    calls = []

    def changes(d):
        calls.append(1)
        d["seen"] = True
        return len(calls)
    for _ in range(3):
        given = {"a": 1}
        changes_got = session_kept.kept(changes, given)
        assert given == {"a": 1, "seen": True}            # as the caller would see it without keeping
    assert changes_got == 3 and len(calls) == 3


def test_a_checker_setting_or_class_attribute_changed_keeps_nothing_until_it_is_put_back(clean):
    """A fixture that changed a setting (a module constant) or a class's method without monkeypatch: seen too."""
    from model_measurement.routes import discharge_level
    from model_measurement.routes.paths import Tied
    session_kept.baseline()
    assert session_kept.keeping()
    real = discharge_level.CREDIT
    try:
        discharge_level.CREDIT = not real
        assert not session_kept.keeping()
    finally:
        discharge_level.CREDIT = real
    assert session_kept.keeping()
    name = next(k for k, v in vars(Tied).items() if callable(v))
    real = vars(Tied)[name]
    try:
        setattr(Tied, name, lambda *a, **k: None)
        assert not session_kept.keeping()
    finally:
        setattr(Tied, name, real)
    assert session_kept.keeping()


def test_the_routes_measured_in_tests_are_the_kept_measure_and_the_checker_holds_the_same():
    """conftest gives routes.measure and the checker's measure_routes the one kept per worker, and the checker keeps
    within a test only that very one (so a test's stand-in is never kept there)."""
    import model_measurement.routes as routes
    assert getattr(routes.measure, "_session_kept", False)
    assert egress.measure_routes is routes.measure is egress._MEASURE_ROUTES
    assert not getattr(routes.measure.__wrapped__, "_session_kept", False)


def test_a_lazily_filled_setting_is_the_sessions_own_only_when_it_holds_the_modules_own_fill(clean):
    """parts._REGISTRY is None until first read: filled by registry() it is taken as the session's; filled with
    anything else (a fake registry, before the real one was ever read), nothing is kept."""
    from rule_format import parts
    session_kept.baseline()
    key = ("rule_format.parts", ("_REGISTRY",))
    first, real = session_kept._SEEN[key], parts._REGISTRY
    try:
        session_kept._SEEN[key] = None
        parts._REGISTRY = {"fake": {}}
        assert not session_kept.keeping()
        parts._REGISTRY = parts.load_registry()
        assert session_kept.keeping()
    finally:
        parts._REGISTRY, session_kept._SEEN[key] = real, first


def test_a_module_a_checker_module_holds_swapped_for_a_fake_keeps_nothing(clean):
    import types
    session_kept.baseline()
    real = egress.copy
    try:
        egress.copy = types.ModuleType("copy")
        assert not session_kept.keeping()
    finally:
        egress.copy = real
    assert session_kept.keeping()


def test_what_is_kept_is_bounded_the_least_recently_asked_let_go_first(clean):
    f = _counted()
    session_kept._KEPT.clear()
    for i in range(session_kept.KEPT_MOST):
        session_kept.kept(f, i)
    session_kept.kept(f, 0)                               # asked again: the most recent
    session_kept.kept(f, "one more")                      # lets 1 go, not 0
    assert len(session_kept._KEPT) == session_kept.KEPT_MOST
    calls = f.calls
    session_kept.kept(f, 0)
    assert f.calls == calls
    session_kept.kept(f, 1)                               # let go: worked out afresh
    assert f.calls == calls + 1


@pytest.fixture(scope="module")
def kept_in_module_setup():
    """A module fixture's setup runs inside the first test's protocol but before the test itself."""
    return session_kept._STATE["may_stand_in"]


def test_a_test_that_can_stand_in_keeps_nothing_through_its_setup_by_conftest_alone(kept_in_module_setup):
    """This module's source names MonkeyPatch, so conftest's hook (not this test) marks it, from its fixtures' setup
    on, as one that may stand in."""
    assert kept_in_module_setup is True and session_kept._STATE["may_stand_in"] is True


def test_conftests_hook_marks_each_test_and_marks_nothing_kept_once_it_is_over(tmp_path):
    """The root conftest's per-test hook: a plain test may keep through its protocol, and after it (even if the test
    raised) nothing is kept until the next test starts."""
    import importlib.util
    import types
    from pathlib import Path
    spec = importlib.util.spec_from_file_location("root_conftest_hook", Path(__file__).resolve().parents[1] / "conftest.py")
    root = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(root)
    plain = tmp_path / "test_plain.py"
    plain.write_text("def test_x():\n    pass\n", encoding="utf-8")
    saved = session_kept._STATE["may_stand_in"]
    try:
        for raised in (False, True):
            hook = root.pytest_runtest_protocol.__wrapped__ if hasattr(root.pytest_runtest_protocol, "__wrapped__") \
                else root.pytest_runtest_protocol
            run = hook(types.SimpleNamespace(fixturenames=["tmp_path"], path=plain), None)
            next(run)
            assert session_kept._STATE["may_stand_in"] is False
            with pytest.raises((StopIteration, RuntimeError) if not raised else ValueError):
                run.throw(ValueError("the test raised")) if raised else next(run)
            assert session_kept._STATE["may_stand_in"] is True
    finally:
        session_kept._STATE["may_stand_in"] = saved


def test_a_rulebook_check_filling_its_own_settings_leaves_keeping_on(clean):
    """rule_format.rulebook notes the repo's file names when first asked (None until then): not code the routes read,
    so not a stand-in (review round 4: every keeping test failed after a rulebook check on the same worker)."""
    from rule_format import rulebook
    assert session_kept.keeping()
    saved = rulebook._repo_file_names
    try:
        rulebook._repo_file_names = None
        rulebook._in_repo("conftest.py")
        assert session_kept.keeping()
    finally:
        rulebook._repo_file_names = saved
