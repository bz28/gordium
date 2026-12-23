"""tests/affected.py: which Linux jobs a CI run needs (ci.yml's `scope` job). The full suite unless a pull request push
changes only the Revit add-in's own C# files; never a skip from a doubt."""
import json
import re
import subprocess
from pathlib import Path

import pytest
import yaml

import affected

REPO = Path(__file__).resolve().parents[1]
CI = REPO / ".github/workflows/ci.yml"


def test_the_safe_files_are_exactly_the_add_ins_csharp():
    # widening this list skips Python tests for more changes: it needs the reasons ci.yml's comment gives
    assert affected.ADDIN == "apps/revit_addin/"
    assert affected.ADDIN_SUFFIXES == (".cs", ".xaml", ".csproj", ".props", ".slnx")


@pytest.mark.parametrize("path", [
    "apps/revit_addin/src/Gordium.Revit.Addin/Pane.cs",
    "apps/revit_addin/src/Gordium.Revit.Addin/Views/ResultsView.xaml",
    "apps/revit_addin/tools/pane_renders/Gordium.Revit.PaneRenders.csproj",
    "apps/revit_addin/Directory.Build.props",
    "apps/revit_addin/Gordium.Worker.slnx",
    "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/MarksTests.cs",
])
def test_an_add_in_file(path):
    assert affected.is_addin(path)


@pytest.mark.parametrize("path", [
    "apps/revit_addin/tools/evals/make_apartment_answer.py",       # Python the tests run
    "apps/revit_addin/tools/tests/test_apartment_eval.py",           # a pytest test
    "apps/revit_addin/README.md",                                     # the docs tests read every .md
    "apps/revit_addin/global.json",                                   # picks the SDK; a .json name rule_format sees
    "apps/revit_addin/src/Gordium.Revit.Reading/packages.lock.json",
    "apps/revit_addin/data/maker_clear_openings.json",
    "apps/revit_addin/install_trial_addin.ps1",
    "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/children_odyssey_check_answer.json",
    "apps/revit_addin/src/X.CS",                                      # not the add-in's own spelling
    "apps/revit_addin/../../packages/design_checker/x.cs",            # leaves the add-in's folder
    "apps/revit_addin_old/Pane.cs",                                  # a folder whose name only starts the same
    "apps/other_app/Pane.cs",
    "apps/revit_addin",
    "packages/design_checker/design_checker/present.py",
    "docs/revit/pane.md",
    ".github/workflows/ci.yml",
    "Marks.cs",
    "",
])
def test_not_an_add_in_file(path):
    assert not affected.is_addin(path)


def test_add_in_only_needs_every_file_and_at_least_one():
    cs = "apps/revit_addin/src/Gordium.Revit.Addin/Pane.cs"
    assert affected.addin_only([cs])
    assert affected.addin_only([cs, "apps/revit_addin/src/Gordium.Revit.Addin/Pane.xaml"])
    assert not affected.addin_only([cs, "packages/design_checker/design_checker/present.py"])
    assert not affected.addin_only([])               # nothing changed (or nothing read): everything
    assert not affected.addin_only([""])


ADDIN_CHANGE = lambda: ["apps/revit_addin/src/Gordium.Revit.Addin/Pane.cs"]
PY_CHANGE = lambda: ["apps/revit_addin/src/Gordium.Revit.Addin/Pane.cs", "packages/design_checker/design_checker/a.py"]


def boom():
    raise RuntimeError("must not be asked")


@pytest.mark.parametrize("event", ["push", "schedule", "workflow_dispatch"])
def test_main_nightly_and_by_hand_are_full(event):
    assert affected.decide(event, "", "", [], ADDIN_CHANGE, boom) == "full"


@pytest.mark.parametrize("action", ["opened", "synchronize", "reopened"])
def test_a_push_of_add_in_files_alone_skips_python(action):
    assert affected.decide("pull_request", action, "", [], ADDIN_CHANGE, boom) == "addin"
    assert affected.decide("pull_request", action, "", [], PY_CHANGE, boom) == "full"


def test_a_push_once_merge_ready_is_on_is_full():
    assert affected.decide("pull_request", "synchronize", "", ["review", "merge-ready"], ADDIN_CHANGE, boom) == "full"


def test_the_merge_ready_label_runs_everything_once_per_head():
    assert affected.decide("pull_request", "labeled", "merge-ready", ["merge-ready"], boom, lambda: False) == "full"
    # its push run was full, or an earlier merge-ready run is going or passed: the label put on again runs nothing
    assert affected.decide("pull_request", "labeled", "merge-ready", ["merge-ready"], boom, lambda: True) == "none"


def test_another_label_runs_nothing():
    assert affected.decide("pull_request", "labeled", "wip", ["wip", "merge-ready"], boom, boom) == "none"


def test_only_a_passed_full_suite_check_counts_as_a_full_run():
    full = affected.FULL_CHECK
    read = lambda runs: (lambda sha: runs)
    ok = lambda n, c="success": {"name": n, "status": "completed", "conclusion": c}
    assert affected.full_run_on("s", read([ok(full)]))
    assert affected.full_run_on("s", read([ok(full, "failure"), ok(full)]))          # a re-run that passed
    for c in ("failure", "cancelled", "skipped", "timed_out"):
        assert not affected.full_run_on("s", read([ok(full, c)]))
    assert not affected.full_run_on("s", read([{"name": full, "status": "in_progress"}]))
    # review round 1: a part that passed proves nothing (its run's other parts may have failed, or the run was the old
    # ci.yml's, which has no `linux full suite`: the merge scripts would then wait for one forever)
    assert not affected.full_run_on("s", read([ok("linux tests (part 1 of 8)"), ok("check")]))
    assert not affected.full_run_on("s", read([ok("linux tests (part 1 of 8)"), ok("linux tests (part 3 of 8)", "failure")]))
    assert not affected.full_run_on("s", read([]))


def test_a_push_run_reads_the_labels_as_they_are_now():
    """Review round 1: merge_batch opens a PR and labels it at once; if the label's run starts first, the push run
    (whose payload has no label) cancels it. The push run then sees merge-ready on the PR now, and runs everything."""
    assert affected.decide("pull_request", "opened", "", [], ADDIN_CHANGE, boom, lambda: ["merge-ready"]) == "full"
    assert affected.decide("pull_request", "opened", "", [], ADDIN_CHANGE, boom, lambda: ["wip"]) == "addin"
    with pytest.raises(RuntimeError):            # cannot tell: main() then says full (test_any_failure_deciding_is_full)
        affected.decide("pull_request", "synchronize", "", [], ADDIN_CHANGE, boom, boom)


def run_main(capsys, *args):
    affected.main(list(args))
    return capsys.readouterr().out.strip()


def test_any_failure_deciding_is_full(capsys, monkeypatch):
    def git_fails(base, head, cwd=None):
        raise subprocess.CalledProcessError(128, "git")
    monkeypatch.setattr(affected, "changed_files", git_fails)
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "HEAD^1", "HEAD", "abc", "7") == "full"

    def api_fails(*a, **k):
        raise OSError("no network")
    monkeypatch.setattr(affected, "full_run_on", api_fails)
    assert run_main(capsys, "pull_request", "labeled", "merge-ready", '["merge-ready"]', "a", "b", "abc", "7") == "full"
    monkeypatch.setattr(affected, "labels_now", api_fails)
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: ADDIN_CHANGE())
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7") == "full"


def test_bad_input_is_full(capsys, monkeypatch):
    # everything else says addin, so only the bad input can make it full
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: ADDIN_CHANGE())
    monkeypatch.setattr(affected, "labels_now", lambda number: [])
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7") == "addin"
    assert run_main(capsys, "pull_request", "synchronize", "", "not json", "a", "b", "abc", "7") == "full"
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "") == "full"   # no PR number


def git(cwd, *args):
    return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", *args],
                          cwd=cwd, capture_output=True, text=True, check=True).stdout.strip()


def write(root, rel, text):
    (root / rel).parent.mkdir(parents=True, exist_ok=True)
    (root / rel).write_text(text, encoding="utf-8")


def test_a_merge_of_main_into_the_pr_is_not_its_change(tmp_path):
    """The diff is GitHub's test merge against its first parent (the base's head), as ci.yml checks it out: a PR of C#
    alone that merged main in (main having moved Python) is still add-in only; its own Python change is not."""
    git(tmp_path, "init", "-q", "-b", "main")
    write(tmp_path, "packages/p/a.py", "a = 1\n")
    write(tmp_path, "apps/revit_addin/src/Pane.cs", "class Pane {}\n")
    git(tmp_path, "add", "-A"); git(tmp_path, "commit", "-qm", "start")
    git(tmp_path, "checkout", "-qb", "pr")
    write(tmp_path, "apps/revit_addin/src/Pane.cs", "class Pane { int x; }\n")
    git(tmp_path, "commit", "-qam", "pane")
    git(tmp_path, "checkout", "-q", "main")
    write(tmp_path, "packages/p/a.py", "a = 2\n")
    git(tmp_path, "commit", "-qam", "python on main")
    git(tmp_path, "checkout", "-q", "pr")
    git(tmp_path, "merge", "-q", "--no-edit", "main")                       # the PR merges main in: a new head
    # GitHub's test merge of the PR's head into the base's head (refs/pull/N/merge): first parent the base
    git(tmp_path, "checkout", "-q", "--detach", "main")
    git(tmp_path, "merge", "-q", "--no-ff", "--no-edit", "pr")
    changed = affected.changed_files("HEAD^1", "HEAD", cwd=tmp_path)
    assert changed == ["apps/revit_addin/src/Pane.cs"]
    assert affected.decide("pull_request", "synchronize", "", [], lambda: changed) == "addin"
    # against the PR's previous push instead, main's Python would be in it: that is not the diff ci.yml takes
    assert "packages/p/a.py" in affected.changed_files("pr^1", "pr", cwd=tmp_path)
    # the PR's own Python change: full
    git(tmp_path, "checkout", "-q", "pr")
    write(tmp_path, "packages/p/b.py", "b = 1\n")
    git(tmp_path, "add", "-A"); git(tmp_path, "commit", "-qm", "python in the pr")
    git(tmp_path, "checkout", "-q", "--detach", "main")
    git(tmp_path, "merge", "-q", "--no-ff", "--no-edit", "pr")
    changed = affected.changed_files("HEAD^1", "HEAD", cwd=tmp_path)
    assert affected.decide("pull_request", "synchronize", "", [], lambda: changed) == "full"


def test_a_rename_counts_both_paths(tmp_path):
    git(tmp_path, "init", "-q", "-b", "main")
    write(tmp_path, "packages/p/Pane.cs", "class Pane { int a; int b; int c; }\n")
    git(tmp_path, "add", "-A"); git(tmp_path, "commit", "-qm", "start")
    (tmp_path / "apps/revit_addin/src").mkdir(parents=True)
    git(tmp_path, "mv", "packages/p/Pane.cs", "apps/revit_addin/src/Pane.cs")
    git(tmp_path, "commit", "-qm", "move")
    changed = affected.changed_files("HEAD^1", "HEAD", cwd=tmp_path)
    assert sorted(changed) == ["apps/revit_addin/src/Pane.cs", "packages/p/Pane.cs"]
    assert not affected.addin_only(changed)


# ---- ci.yml uses the decision as tests/affected.py means it ------------------------------------------------------

@pytest.fixture(scope="module")
def ci():
    return yaml.safe_load(CI.read_text(encoding="utf-8"))


def test_the_label_starts_ci_and_never_cancels_a_run(ci):
    on = ci[True]                       # YAML reads `on:` as true
    assert on["pull_request"]["types"] == ["opened", "synchronize", "reopened", "labeled", "ready_for_review"]
    assert "schedule" in on and "workflow_dispatch" in on and on["push"]["branches"] == ["main"]
    cancel = ci["concurrency"]["cancel-in-progress"]
    assert "github.event.action != 'labeled'" in cancel
    assert "format('-label-{0}', github.event.label.name)" in ci["concurrency"]["group"]
    # merge-ready and full-ci share the PR's group (queued behind its push run, never cancelled); any other label not
    assert "github.event.label.name != 'merge-ready' && github.event.label.name != 'full-ci'" in ci["concurrency"]["group"]


SKIPPED_ON_ADDIN = ("!cancelled() && needs.scope.outputs.mode != 'addin' && needs.scope.outputs.mode != 'draft' && "
                    "needs.scope.outputs.mode != 'none'")


def test_only_the_python_jobs_skip_on_an_add_in_push(ci):
    jobs = ci["jobs"]
    for name in ("linux_tests", "linux_checks", "linux_full_suite"):
        assert SKIPPED_ON_ADDIN in jobs[name]["if"], name          # a failed decision (no mode) runs them
    assert "addin" not in jobs["revit_worker_client"]["if"]
    assert jobs["revit_worker_client"]["needs"] == "scope"


def test_the_full_suite_check_needs_a_full_run_that_passed(ci):
    job = ci["jobs"]["linux_full_suite"]
    assert job["name"] == "linux full suite"
    assert set(job["needs"]) == {"scope", "check"}
    run = job["steps"][0]["run"]
    assert 'test "${{ needs.scope.outputs.mode }}" = full' in run and 'test "${{ needs.check.result }}" = success' in run


def test_check_passes_on_an_add_in_push_only_when_the_parts_were_skipped_for_it(ci):
    job = ci["jobs"]["check"]
    assert set(job["needs"]) == {"scope", "linux_tests", "linux_checks", "draft_tests"}
    run = job["steps"][0]["run"]
    assert 'test "${{ needs.scope.result }}" = success' in run
    assert 'test "${{ needs.linux_tests.result }}" = skipped && test "${{ needs.linux_checks.result }}" = skipped' in run
    assert 'test "${{ needs.linux_tests.result }}" = success && test "${{ needs.linux_checks.result }}" = success' in run


def test_scope_answers_full_unless_told_otherwise(ci):
    run = ci["jobs"]["scope"]["steps"][-1]["run"]
    assert run.startswith("mode=full\n")
    assert "|| out=full" in run and "*) mode=full ;;" in run
    assert "HEAD^1 HEAD" in run                                   # the test merge against the base's head
    assert ci["jobs"]["scope"]["steps"][0]["with"]["fetch-depth"] == 2


def test_the_full_suite_check_name_is_ci_s(ci):
    assert affected.FULL_CHECK == ci["jobs"]["linux_full_suite"]["name"]


def test_the_scope_job_may_read_checks_and_labels(ci):
    assert ci["jobs"]["scope"]["permissions"] == {"contents": "read", "checks": "read", "issues": "read",
                                                  "pull-requests": "read"}
    assert '"$HEAD_SHA" "$PR" "$DRAFT")' in ci["jobs"]["scope"]["steps"][-1]["run"]


def test_check_and_the_csharp_tests_skip_only_for_a_label_that_needs_no_run(ci):
    jobs = ci["jobs"]
    assert jobs["check"]["if"] == "${{ always() && needs.scope.outputs.mode != 'none' }}"
    assert jobs["revit_worker_client"]["if"] == ("${{ !cancelled() && needs.scope.outputs.mode != 'none' && "
                                                 "(needs.scope.outputs.mode != 'draft' || needs.scope.outputs.csharp != 'no-csharp') }}")


# ---- drafts (GOD-161): a draft push runs its own packages' tests; full-ci, ready and merge-ready run everything ------

DRAFT = lambda: True
FULL_CI = "full-ci"


@pytest.mark.parametrize("action", ["opened", "synchronize", "reopened"])
def test_a_draft_push_runs_only_its_own_packages(action):
    assert affected.decide("pull_request", action, "", [], PY_CHANGE, boom, lambda: [], DRAFT) == "draft"
    # the same push on a PR ready for review: everything, as before
    assert affected.decide("pull_request", action, "", [], PY_CHANGE, boom, lambda: [], lambda: False) == "full"
    # a draft of the add-in's C# alone: the C# tests only, as before
    assert affected.decide("pull_request", action, "", [], ADDIN_CHANGE, boom, lambda: [], DRAFT) == "addin"


def test_full_ci_on_a_draft_runs_everything_on_every_push_while_it_stays():
    for labels, now in (([FULL_CI], boom), ([], lambda: [FULL_CI]), (["merge-ready"], boom), ([], lambda: ["merge-ready"])):
        assert affected.decide("pull_request", "synchronize", "", labels, PY_CHANGE, boom, now, DRAFT) == "full"
        assert affected.decide("pull_request", "synchronize", "", labels, ADDIN_CHANGE, boom, now, DRAFT) == "full"


@pytest.mark.parametrize("action, label", [("labeled", FULL_CI), ("labeled", "merge-ready"), ("ready_for_review", "")])
def test_full_ci_merge_ready_and_ready_run_everything_once_per_head(action, label):
    assert affected.decide("pull_request", action, label, [label], boom, lambda: False, boom, boom) == "full"
    # a full run on this head passed already (an earlier full-ci, merge-ready or ready run): nothing more
    assert affected.decide("pull_request", action, label, [label], boom, lambda: True, boom, boom) == "none"


def test_a_file_every_test_reads_runs_everything_even_on_a_draft():
    for f in affected.EVERYTHING:
        assert affected.decide("pull_request", "synchronize", "", [], lambda: [f], boom, lambda: [], DRAFT) == "full"
    # no changed file read (or nothing changed): everything, as for any other push
    assert affected.decide("pull_request", "synchronize", "", [], lambda: [], boom, lambda: [], DRAFT) == "full"
    assert affected.decide("pull_request", "synchronize", "", [], lambda: [""], boom, lambda: [], DRAFT) == "full"


def test_not_knowing_whether_it_is_a_draft_is_full(capsys, monkeypatch):
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: PY_CHANGE())
    monkeypatch.setattr(affected, "labels_now", lambda number: [])

    def api_fails(number):
        raise OSError("no network")
    monkeypatch.setattr(affected, "draft_now", api_fails)
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true") == "full"
    # the payload says ready: the API is never asked, and it's a full run
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "false") == "full"
    # marked ready since the push (the API says not a draft): full
    monkeypatch.setattr(affected, "draft_now", lambda number: False)
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true") == "full"


def test_a_draft_says_its_tests_and_whether_csharp_runs(capsys, monkeypatch):
    """The dry run of a draft push: the three lines ci.yml's scope reads."""
    monkeypatch.setattr(affected, "labels_now", lambda number: [])
    monkeypatch.setattr(affected, "draft_now", lambda number: True)
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: [
        "packages/design_checker/design_checker/present.py", "packages/rule_format/rule_format/formula.py",
        "docs/revit/pane.md"])
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true").splitlines() == [
        "draft", "packages/design_checker/tests packages/rule_format/tests tests/test_shard_docs.py", "no-csharp"]
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: [
        "apps/revit_addin/src/Gordium.Revit.Addin/Pane.cs", "packages/design_checker/design_checker/present.py"])
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true").splitlines() == [
        "draft", "packages/design_checker/tests", "csharp"]
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: ["docs/x.md", "README.md"])
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true").splitlines() == [
        "draft", "packages/rule_format/tests/test_docs_index.py tests/test_shard_docs.py", "no-csharp"]
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: [".gitignore"])
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true").splitlines() == [
        "draft", "", "no-csharp"]
    # a helper every package's tests read (review round 1): everything
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: ["tests/session_kept.py"])
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true") == "full"
    # a path the draft can't scope: full, never a guess
    monkeypatch.setattr(affected, "changed_files", lambda base, head, cwd=None: ["packages/../conftest.py"])
    assert run_main(capsys, "pull_request", "synchronize", "", "[]", "a", "b", "abc", "7", "true") == "full"


@pytest.mark.parametrize("changed, tests, csharp", [
    (["packages/design_checker/design_checker/egress.py"], ["packages/design_checker/tests"], False),
    # a test file other tests name (here a docstring of excel_export's): their folders run too; a few extra is cheap
    (["packages/design_checker/tests/test_egress.py"], ["packages/design_checker/tests", "packages/excel_export/tests"],
     False),
    (["packages/rule_format/README.md", "packages/site_lookup/site_lookup/x.py"], ["packages/rule_format/tests",
                                                                                  "packages/site_lookup/tests",
                                                                                  "tests/test_shard_docs.py"], False),
    (["regulations/jurisdictions/new_york/ithaca_city/5_zoning_rules/R-1a.yaml"], ["packages/rule_format/tests"], False),
    (["tests/affected.py"], ["tests"], False),
    # check_shards.py is named by a rule_format test too
    (["tests/test_shard_docs.py", "tests/test_durations.json", "tests/check_shards.py"],
     ["packages/rule_format/tests", "tests"], False),
    ([".github/workflows/ci.yml"], ["tests"], False),                      # tests/test_affected.py pins it (round 1)
    (["test_data/test_sites/new_york/ithaca_city/four_unit_apartment/x.json"],
     ["packages/design_checker/tests", "packages/model_measurement/tests", "packages/rule_format/tests"], False),
    (["apps/revit_addin/tools/evals/make_apartment_answer.py"], ["apps/revit_addin/tools/tests",
                                                               "packages/design_checker/tests",
                                                               "packages/rule_format/tests"], False),
    (["apps/revit_addin/tools/pane_renders/Pane.cs"], [], True),
    (["apps/revit_addin/src/Gordium.Revit.Addin/Pane.cs"], [], True),
    (["apps/revit_addin/src/Gordium.Revit.Reading/packages.lock.json"], [], True),
    # the plugin's tests are design_checker's (host_source); its own tests/ holds in-Rhino scripts (review round 1)
    (["apps/rhino_plugin/gordium_check.py"], ["packages/design_checker/tests", "packages/rule_format/tests"], False),
    (["docs/revit/pane.md", "README.md", "docs/glossary.md"], ["packages/rule_format/tests/test_docs_index.py",
                                                               "tests/test_shard_docs.py"], False),         # round 2
    (["apps/revit_addin/global.json", ".gitignore"], [], True),
    (["packages/nope/x.py"], [], False),                                # no such tests folder: nothing
])
def test_a_drafts_tests_are_its_own_packages(changed, tests, csharp):
    """At least these (a folder whose file names one of them in a comment runs too: never brittle on an unrelated
    edit, review round 4), and nothing where nothing is expected."""
    got, got_csharp = affected.draft_tests(changed)
    assert set(tests) <= set(got) and (tests or not got), (got, tests)
    assert got_csharp == csharp


@pytest.mark.parametrize("bad", ["conftest.py", "pyproject.toml", "packages/../conftest.py", "tests/session_kept.py",
                                 "tests/host_source.py", "tests/moved_names.py", "tests/record_calls.py"])
def test_a_draft_change_no_package_can_scope_raises(bad):
    with pytest.raises(ValueError):
        affected.draft_tests([bad])


def _runs(job, mode, csharp="no-csharp"):
    """Whether a job of ci.yml runs for this scope (its `if`, read as GitHub would for these outputs)."""
    cond = job.get("if", "True").strip()
    cond = cond[3:-2].strip() if cond.startswith("${{") else cond
    cond = (cond.replace("!cancelled()", "True").replace("always()", "True")
            .replace("needs.scope.outputs.mode", repr(mode)).replace("needs.scope.outputs.csharp", repr(csharp))
            .replace("&&", " and ").replace("||", " or ").replace("!=", " != "))
    return eval(cond)                                           # only ci.yml's own conditions, read from the file


SCOPE_JOBS = ("linux_tests", "linux_checks", "draft_tests", "check", "linux_full_suite", "revit_worker_client",
              "revit_addin_build")


@pytest.mark.parametrize("mode, csharp, runs", [
    # the add-in's compile (GOD-119, about 40 s) runs on every push, a draft's too
    ("full", "csharp", {"linux_tests", "linux_checks", "check", "linux_full_suite", "revit_worker_client",
                        "revit_addin_build"}),
    ("draft", "no-csharp", {"draft_tests", "check", "revit_addin_build"}),
    ("draft", "csharp", {"draft_tests", "check", "revit_worker_client", "revit_addin_build"}),
    ("addin", "csharp", {"check", "revit_worker_client", "revit_addin_build"}),
    ("none", "csharp", set()),
])
def test_which_jobs_each_scope_runs(ci, mode, csharp, runs):
    """The dry run: a full run is 8 test parts, the checks, check, the full-suite check and the C# tests; a draft is
    its two parts and check (and the C# tests where C# changed), never `linux full suite`."""
    assert {j for j in SCOPE_JOBS if _runs(ci["jobs"][j], mode, csharp)} == runs
    assert ci["jobs"]["draft_tests"]["strategy"]["matrix"]["part"] == [1, 2]
    assert ci["jobs"]["linux_tests"]["strategy"]["matrix"]["part"] == [1, 2, 3, 4, 5, 6, 7, 8]


def test_a_failed_decision_runs_everything(ci):
    # no mode at all (the scope job failed): every full job runs, the draft's doesn't
    assert {j for j in SCOPE_JOBS if _runs(ci["jobs"][j], "")} >= {"linux_tests", "linux_checks", "linux_full_suite"}
    assert not _runs(ci["jobs"]["draft_tests"], "")


def test_the_draft_job_runs_only_the_scopes_test_folders(ci):
    run = ci["jobs"]["scope"]["steps"][-1]["run"]
    assert "grep -Eq '^([a-z0-9_/.]+( [a-z0-9_/.]+)*)?$' || mode=full" in run        # never more than test paths
    steps = ci["jobs"]["draft_tests"]["steps"]
    tests = next(s for s in steps if s.get("name", "").startswith("The draft's own packages' tests"))
    assert tests["env"]["TESTS"] == "${{ needs.scope.outputs.tests }}"
    assert "--shard ${{ matrix.part }}/2 $TESTS" in tests["run"]


@pytest.mark.parametrize("changed, want", [
    # a shared test helper runs every test folder that imports it (review round 2)
    (["packages/model_measurement/tests/test_measure.py"], {"packages/design_checker/tests", "packages/excel_export/tests",
                                                          "packages/model_measurement/tests", "packages/project_report/tests"}),
    (["packages/model_measurement/tests/routes_layouts.py"], {"packages/design_checker/tests",
                                                            "packages/model_measurement/tests"}),
    (["apps/revit_addin/tools/evals/make_ny_build_data.py"], {"apps/revit_addin/tools/tests", "packages/design_checker/tests",
                                                            "packages/model_measurement/tests"}),
    # loaded by file path, and through a helper of a helper (review round 3)
    (["packages/rule_format/tests/test_parts.py"], {"packages/rule_format/tests", "packages/design_checker/tests",
                                                  "packages/model_measurement/tests", "packages/rule_drafting/tests"}),
    (["packages/site_lookup/tests/test_lookup.py"], {"packages/site_lookup/tests", "packages/design_checker/tests"}),
    (["apps/revit_addin/tools/evals/make_apartment_answer.py"], {"apps/revit_addin/tools/tests",
                                                               "packages/design_checker/tests"}),
    (["packages/model_measurement/tests/make_eval_comparison.py"], {"packages/model_measurement/tests",
                                                                   "packages/design_checker/tests"}),
    (["apps/revit_addin/tests/Gordium.Revit.Reading.Tests/real_site.py"], {"packages/design_checker/tests"}),
    # any Markdown file: the docs tests (the docs index, its links, every doc's header)
    (["docs/new_note.md"], {"packages/rule_format/tests/test_docs_index.py", "tests/test_shard_docs.py"}),
])
def test_a_shared_helper_or_a_doc_runs_the_tests_that_read_it(changed, want):
    got, _ = affected.draft_tests(changed)
    assert want <= set(got), set(want) - set(got)


def test_importers_reads_each_way_a_test_imports_a_helper(tmp_path):
    t = tmp_path / "packages/a/tests"
    t.mkdir(parents=True)
    for i, line in enumerate(["import helper", "from helper import box", "from x.helper import box",
                              "from x import helper", "import os, helper"]):
        (tmp_path / f"packages/p{i}/tests").mkdir(parents=True)
        (tmp_path / f"packages/p{i}/tests/test_x.py").write_text(line + "\n", encoding="utf-8")
    (tmp_path / "packages/q/tests").mkdir(parents=True)
    (tmp_path / "packages/q/tests/test_y.py").write_text("import helpers\nhelper_x = 1\n", encoding="utf-8")
    # by file path, and a helper of a helper (round 3)
    (tmp_path / "packages/r/tests").mkdir(parents=True)
    (tmp_path / "packages/r/tests/test_z.py").write_text('load(HERE / "helper.py")\n', encoding="utf-8")
    (tmp_path / "packages/s/tests").mkdir(parents=True)
    (tmp_path / "packages/s/tests/middle.py").write_text("import helper\n", encoding="utf-8")
    (tmp_path / "packages/t/tests").mkdir(parents=True)
    (tmp_path / "packages/t/tests/test_w.py").write_text("from middle import x\n", encoding="utf-8")
    # an import line, then the helper's name at the start of the next line: not an import (round 4)
    (tmp_path / "packages/u/tests").mkdir(parents=True)
    (tmp_path / "packages/u/tests/test_v.py").write_text("import os\nimport sys\n\nhelper = 1\n", encoding="utf-8")
    assert affected.importers("packages/a/tests/helper.py", tmp_path) == (
        {f"packages/p{i}/tests" for i in range(5)} | {"packages/r/tests", "packages/s/tests", "packages/t/tests"})


def test_the_draft_runs_the_quick_rule_checks(ci):
    runs = [s.get("run", "") for s in ci["jobs"]["draft_tests"]["steps"]]
    for check in ("python -m rule_format", "python -m rule_format publish --check", "python -m section_labeling coverage --check",
                  "python -m section_labeling audit --check", "python -m rule_export --check",
                  "python -m project_report --check", "python -m design_checker.goldens --check"):
        assert check in runs, check
