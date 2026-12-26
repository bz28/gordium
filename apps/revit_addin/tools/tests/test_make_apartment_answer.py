"""The Revit pane's four-unit apartment answer (tests/Gordium.Revit.Reading.Tests/answers/
four_unit_apartment_check_answer.json, read by ResultViewsTests, ResultViewListTests, the other pane tests and the pane
renders) is made by tools/evals/make_apartment_answer.py from the checker, never committed. Until 2026-11-27 it was committed
and test_pane_answer_fresh.py failed whenever a rule change moved it (PR #181 review rounds 13 to 16), so almost every
rule PR changed it and conflicted with every other waiting PR. These tests hold what replaced that: the tool writes the
checker's answer exactly as the worker writes it and never writes an error; every CI job that runs the C# tests
makes it first; and a C# build without it stops and says how to make it. That git never tracks it is held by
packages/rule_format/tests/test_generated_not_committed.py (nothing under apps/ may start a process: test_check.py's
console-window check; and pytest collects only packages/ and apps/revit_addin/tools, never the top-level tests/)."""

from __future__ import annotations

import json
import sys
from pathlib import Path

import pytest
import yaml

TOOLS = Path(__file__).resolve().parents[1]
REPO = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(TOOLS / "evals"))

import make_apartment_answer as tool  # noqa: E402

ANSWER = "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/four_unit_apartment_check_answer.json"


def test_the_tool_answers_the_apartments_trial_request_into_the_file_the_pane_tests_read():
    assert tool.OUT == REPO / ANSWER
    assert tool.REQUEST == REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json"
    assert tool.REQUEST.is_file()


def test_it_writes_the_checkers_answer_as_the_worker_writes_it(tmp_path):
    given = []
    made = {"id": 1, "ok": True, "result": {"view": {"items": [{"id": "a", "sign": "≥", "status": "needs_review"}]}},
            "about": {"protocol": "1.3"}}

    def answer(request):
        given.append(request)
        return made

    order = []
    out = tool.write(tmp_path / "answers" / "a.json", answer=lambda r: order.append("answer") or answer(r),
                     publish=lambda: order.append("publish") or [])
    assert order == ["publish", "answer"]                    # the laws are published before the checker answers
    assert given == [json.loads(tool.REQUEST.read_text(encoding="utf-8"))]
    assert out.read_bytes() == json.dumps(made, indent=1, ensure_ascii=False).encode("utf-8")   # "≥" kept, LF only
    assert [p.name for p in out.parent.iterdir()] == ["a.json"]                                  # no temporary file left


@pytest.mark.parametrize("bad", [{"id": 1, "ok": False, "error": {"message": "boom"}}, {"id": 1, "ok": True}, None,
                                 {"id": 1, "ok": False, "result": {"view": {"items": []}}}])
def test_a_checker_error_is_never_written_and_the_earlier_file_stays(tmp_path, bad):
    out = tmp_path / "a.json"
    out.write_text("earlier", encoding="utf-8")
    with pytest.raises(tool.CheckerFailed):
        tool.write(out, answer=lambda request: bad, publish=lambda: [])
    assert out.read_text(encoding="utf-8") == "earlier"
    assert [p.name for p in tmp_path.iterdir()] == ["a.json"]


def test_a_law_that_cant_be_published_is_never_answered_without_and_the_earlier_file_stays(tmp_path):
    """A law with no current certificate gives no rules (rule_format.published.frozen): an answer made then would be
    the checker's without that law, so the tool stops before asking the checker (merge of #228, 2026-11-27)."""
    out = tmp_path / "a.json"
    out.write_text("earlier", encoding="utf-8")
    asked = []
    with pytest.raises(tool.CheckerFailed, match="isn't published"):
        tool.write(out, answer=lambda request: asked.append(request) or {"ok": True, "result": {}},
                   publish=lambda: ["new_york_state: a problem"])
    assert asked == [] and out.read_text(encoding="utf-8") == "earlier"


def test_by_default_it_publishes_with_the_same_ensure_the_tests_and_ci_use(monkeypatch, tmp_path):
    from rule_format import published
    monkeypatch.setattr(published, "ensure", lambda: ["stand-in law"])
    with pytest.raises(tool.CheckerFailed, match="stand-in law"):
        tool.write(tmp_path / "a.json", answer=lambda request: {"ok": True, "result": {}})


@pytest.mark.parametrize("module", ["rule_format", "design_checker"])
def test_a_checker_of_another_checkout_is_refused_and_nothing_is_published_or_written(monkeypatch, tmp_path, module):
    import design_checker
    import rule_format.rulebook
    from rule_format import published
    if module == "rule_format":
        monkeypatch.setattr(rule_format.rulebook, "REPO", tmp_path / "other")
    else:
        monkeypatch.setattr(design_checker, "__file__", str(tmp_path / "other/packages/design_checker/__init__.py"))
    ran = []
    monkeypatch.setattr(published, "ensure", lambda: ran.append("publish") or [])
    with pytest.raises(tool.CheckerFailed, match="not from this checkout"):
        tool.write(tmp_path / "a.json", answer=lambda request: ran.append("answer") or {"ok": True, "result": {}})
    assert ran == [] and not (tmp_path / "a.json").exists()
    monkeypatch.undo()
    tool.own_checkout()                                     # the real imports (PYTHONPATH or pip install -e) are this one's


def _steps_running(job: dict, words: str) -> list[int]:
    return [n for n, step in enumerate(job.get("steps") or []) if words in str(step.get("run") or "")]


def test_every_ci_job_that_runs_the_csharp_tests_makes_the_answer_first_after_installing_the_checker():
    jobs = 0
    for workflow in sorted((REPO / ".github/workflows").glob("*.yml")):
        for name, job in (yaml.safe_load(workflow.read_text(encoding="utf-8")).get("jobs") or {}).items():
            tests = _steps_running(job, "dotnet test")
            if not tests:
                continue
            jobs += 1
            made = _steps_running(job, "python apps/revit_addin/tools/evals/make_apartment_answer.py")
            installed = _steps_running(job, "pip install")
            published = [n for n in _steps_running(job, "python -m rule_format publish")
                         if "--check" not in job["steps"][n]["run"]]
            assert made and installed and published, f"{workflow.name} {name}: make the apartment answer before dotnet test"
            assert installed[0] < published[0] < made[0] < tests[0],                 f"{workflow.name} {name}: install, publish the laws, then make the answer, then test"
            assert "working-directory" not in job["steps"][made[0]], "the tool runs from the repository folder"
    assert jobs >= 2                        # the Ubuntu leg (ci.yml) and the Windows leg (windows.yml)


def test_every_ci_job_that_runs_the_csharp_tests_makes_the_twelve_unit_answer_and_fails_without_it():
    """The tests of what only the twelve-unit building shows fail where its answer isn't made (MadeAnswers.Need); four of them
    failed unseen until 2026-12-23, as no CI job made it. So each job running dotnet test makes it before the tests, and
    every dotnet test step sets GORDIUM_TWELVE_UNIT_CI=1, under which TwelveUnitAnswerTests fails if it is missing."""
    jobs = 0
    for workflow in sorted((REPO / ".github/workflows").glob("*.yml")):
        for name, job in (yaml.safe_load(workflow.read_text(encoding="utf-8")).get("jobs") or {}).items():
            tests = _steps_running(job, "dotnet test")
            if not tests:
                continue
            jobs += 1
            twelve = [n for n in _steps_running(job, "python apps/revit_addin/tools/evals/make_apartment_answer.py")
                      if "twelve_unit" in job["steps"][n]["run"].split()]
            assert twelve and twelve[0] < tests[0], f"{workflow.name} {name}: make the twelve-unit answer before dotnet test"
            run = job["steps"][twelve[0]]["run"]
            # made in the background while the tests compile: the step waits on it and fails with it
            assert "wait $twelve || status=$?" in run and "exit $status" in run, f"{workflow.name} {name}"
            assert job["steps"][twelve[0]].get("shell") == "bash" or (job.get("defaults") or {}).get("run", {}).get("shell") == "bash"
            for n in tests:
                assert (job["steps"][n].get("env") or {}).get("GORDIUM_TWELVE_UNIT_CI") == "1", f"{workflow.name} {name} step {n}"
    assert jobs >= 2
    guard = (REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/TwelveUnitAnswerTests.cs").read_text(encoding="utf-8")
    assert 'CiFlag = "GORDIUM_TWELVE_UNIT_CI"' in guard
    assert f'"{tool.BUILDINGS["twelve_unit"][1].name}"' in guard


def test_a_csharp_build_that_reads_the_answers_stops_without_the_apartments_and_says_how_to_make_it():
    projects = [p for p in sorted((REPO / "apps/revit_addin").rglob("*.csproj")) if "/bin/" not in p.as_posix()
                and "/obj/" not in p.as_posix()]
    readers = [p for p in projects
               if p.parent == REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests" or "answers/" in p.read_text(encoding="utf-8")]
    assert len(readers) >= 2                # the pane tests and the pane renders
    for p in readers:
        text = p.read_text(encoding="utf-8")
        at = text.index('<Target Name="GordiumApartmentAnswerMade" BeforeTargets="Build"')
        target = text[at:text.index("</Target>", at)]
        checked = target.split("!Exists('$(MSBuildThisFileDirectory)", 1)[1].split("')", 1)[0]
        assert (p.parent / checked).resolve() == (REPO / ANSWER).resolve(), p
        assert "<Error Text=" in target and "python apps/revit_addin/tools/evals/make_apartment_answer.py" in target


def test_the_twelve_unit_building_is_answered_from_its_revit_request_into_its_own_file_beside_the_apartments():
    request, out = tool.BUILDINGS["twelve_unit"]
    assert request == REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json"
    assert request.is_file()
    assert out == REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/twelve_unit_apartment_check_answer.json"
    assert tool.BUILDINGS["four_unit"] == (tool.REQUEST, tool.OUT)


def test_it_answers_each_building_named_in_order_the_four_unit_when_none_and_stops_at_the_first_that_fails(monkeypatch, capsys):
    wrote = []

    def write(out, request):
        wrote.append(request)
        if "twelve" in request.parent.name and fail:
            raise tool.CheckerFailed("boom")
        return out

    monkeypatch.setattr(tool, "write", write)
    fail = False
    assert tool.main([]) == 0 and wrote == [tool.REQUEST]
    wrote.clear()
    assert tool.main(["twelve_unit", "four_unit"]) == 0
    assert wrote == [tool.BUILDINGS["twelve_unit"][0], tool.REQUEST]
    wrote.clear()
    fail = True
    assert tool.main(["twelve_unit", "four_unit"]) == 1 and wrote == [tool.BUILDINGS["twelve_unit"][0]]
    assert "boom" in capsys.readouterr().err
    wrote.clear()
    assert tool.main(["four_unit", "six_unit"]) == 2 and wrote == []         # a name it doesn't know: nothing made
    assert "six_unit" in capsys.readouterr().err


def test_ci_draws_the_pane_for_every_pr_that_changes_it_from_both_buildings_answers_and_keeps_the_pictures():
    """The pane renders job (.github/workflows/pane_renders.yml): it runs on a pull request that changes the pane, the
    checker or the two buildings; it makes both buildings' answers (the four-unit's before the tool's build, which
    needs it; the twelve-unit's before the drawing), then draws, then uploads the pictures even when a check failed."""
    workflow = yaml.safe_load((REPO / ".github/workflows/pane_renders.yml").read_text(encoding="utf-8"))
    paths = workflow[True]["pull_request"]["paths"]                       # YAML 1.1 reads the key `on` as True
    for p in ("apps/revit_addin/**", "packages/design_checker/**", ".github/workflows/pane_renders.yml",
              "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/**",
              "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/**"):
        assert p in paths
    job = workflow["jobs"]["pane_renders"]
    assert job["runs-on"].startswith("windows")                           # WPF draws only on Windows
    tool_runs = "python apps/revit_addin/tools/evals/make_apartment_answer.py"
    four = [n for n in _steps_running(job, tool_runs) if "four_unit" in job["steps"][n]["run"]]
    twelve = [n for n in _steps_running(job, tool_runs) if "twelve_unit" in job["steps"][n]["run"]]
    built = _steps_running(job, "dotnet build -c Release tools/pane_renders")
    drawn = _steps_running(job, "dotnet run -c Release --project tools/pane_renders")
    installed = _steps_running(job, "pip install")
    assert installed and four and twelve and built and drawn
    # the twelve-unit's checklist left blank too, which renders 03f and 03m rank (GOD-105)
    assert any("twelve_unit_unstated" in job["steps"][n]["run"] for n in twelve)
    assert installed[0] < four[0] <= built[0] and twelve[0] < drawn[0] and built[0] < drawn[0]
    upload = [s for s in job["steps"] if str(s.get("uses", "")).startswith("actions/upload-artifact")]
    assert len(upload) == 1 and upload[0]["if"] == "always()"
    assert upload[0]["with"]["path"] == "${{ env.RENDERS }}"


def test_the_use_conflict_building_is_the_four_units_request_stated_as_a_house_of_group_a1(tmp_path):
    """GOD-12 item 4: the four-unit building's request with the use one_family_detached and Group A-1 (the use and the
    occupancy group disagree), into its own file; the request on disk is never changed."""
    request, out = tool.BUILDINGS["four_unit_use_conflict"]
    assert request == tool.REQUEST
    assert out == REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/four_unit_use_conflict_check_answer.json"
    before = request.read_text(encoding="utf-8")
    sent = []
    tool.write(tmp_path / "a.json", request, answer=lambda r: sent.append(r) or {"ok": True, "result": {}},
               publish=lambda: [], change=tool.CHANGES["four_unit_use_conflict"])
    assert sent[0]["facts"]["use"] == "one_family_detached"
    assert sent[0]["interior"]["building"]["occupancy_groups"] == ["A-1"]
    assert sent[0]["interior"]["rooms"] == json.loads(before)["interior"]["rooms"]
    assert request.read_text(encoding="utf-8") == before
    # a checker error names the building made, never only the four units' request it was made from (review round 2)
    with pytest.raises(tool.CheckerFailed, match=r"four_unit_apartment/revit_check_site_request\.json \(changed: four_unit_use_conflict\)"):
        tool.write(tmp_path / "b.json", request, answer=lambda r: {"ok": False}, publish=lambda: [],
                   change=tool.CHANGES["four_unit_use_conflict"])
    assert not (tmp_path / "b.json").exists()


def test_the_use_read_building_states_only_the_apartments_by_their_function_never_their_use(tmp_path):
    """Render 16u's building: the four apartments (by their Revit ids, never their names) lose Gordium: Use and gain
    Gordium: Function Residential, so the checker reads their uses and asks to confirm them; every other room, and the
    request on disk, is left as it was."""
    request, out = tool.BUILDINGS["four_unit_use_read"]
    assert request == tool.REQUEST
    assert out == REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/four_unit_use_read_check_answer.json"
    before = request.read_text(encoding="utf-8")
    sent = []
    tool.write(tmp_path / "a.json", request, answer=lambda r: sent.append(r) or {"ok": True, "result": {}},
               publish=lambda: [], change=tool.CHANGES["four_unit_use_read"])
    rooms = {r["id"]: r for r in sent[0]["interior"]["rooms"]}
    was = {r["id"]: r for r in json.loads(before)["interior"]["rooms"]}
    assert set(rooms) == set(was) and tool.APARTMENT_ROOMS <= set(rooms)
    for rid, room in rooms.items():
        if rid in tool.APARTMENT_ROOMS:
            assert "use" not in room and room["function"] == "residential"
            assert {k: v for k, v in room.items() if k != "function"} == {k: v for k, v in was[rid].items() if k != "use"}
        else:
            assert room == was[rid]
    assert request.read_text(encoding="utf-8") == before
    # a request without those rooms is refused, never answered as if they were read
    with pytest.raises(tool.CheckerFailed, match="APARTMENT_ROOMS"):
        tool.CHANGES["four_unit_use_read"]({"interior": {"rooms": []}})


def test_a_checker_error_names_which_buildings_request_it_was(tmp_path):
    """Both buildings' requests are named revit_check_site_request.json: an error names the request by its path in the
    repository, so a run of both says which one failed (review round 1)."""
    request, _ = tool.BUILDINGS["twelve_unit"]
    with pytest.raises(tool.CheckerFailed, match="twelve_unit_apartment/revit_check_site_request.json"):
        tool.write(tmp_path / "a.json", request, answer=lambda r: {"ok": False}, publish=lambda: [])


def test_on_ci_a_missing_buildings_answer_fails_the_drawing_never_leaves_its_pictures_out_quietly():
    """The pane renders job tells the tool it runs on CI, and the tool then fails a check when the twelve-unit answer
    is missing (else its pictures would be left out with the job green: review round 1)."""
    workflow = yaml.safe_load((REPO / ".github/workflows/pane_renders.yml").read_text(encoding="utf-8"))
    job = workflow["jobs"]["pane_renders"]
    drawn = [s for s in job["steps"] if "dotnet run -c Release --project tools/pane_renders" in str(s.get("run"))]
    assert len(drawn) == 1 and drawn[0]["env"]["GORDIUM_PANE_RENDERS_CI"] == "1"
    program = (REPO / "apps/revit_addin/tools/pane_renders/Program.cs").read_text(encoding="utf-8")
    assert 'Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1"' in program
    assert f'Path.Combine(answers, "{tool.BUILDINGS["twelve_unit"][1].name}")' in program


def test_the_tool_fails_the_job_with_any_failed_check_never_a_count_a_shell_cuts_to_zero():
    """The tool's exit is 1 for any failed check, never the count (a shell keeps 8 bits: 256 fails would read as 0 and
    the job pass; review round 2)."""
    program = (REPO / "apps/revit_addin/tools/pane_renders/Program.cs").read_text(encoding="utf-8")
    assert "return Failures == 0 ? 0 : 1;" in program
    assert "return Failures;" not in program


def test_the_unstated_twelve_unit_building_leaves_the_checklist_blank_and_nothing_else(tmp_path):
    """Renders 03f and 03m rank the checklist by what each blank line settles: the twelve-unit's request with the
    facts its 2026-12-21 re-save stated (UNSTATED) and its "has none" ticks taken off, every other fact and part as
    sent; the request on disk is never changed."""
    request, out = tool.BUILDINGS["twelve_unit_unstated"]
    assert request == tool.BUILDINGS["twelve_unit"][0]
    assert out == REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/twelve_unit_apartment_unstated_check_answer.json"
    before = request.read_text(encoding="utf-8")
    was = json.loads(before)
    assert set(tool.UNSTATED) <= set(was["interior"]["building"]) and was["interior"]["has_none"]   # stated as sent
    sent = []
    tool.write(tmp_path / "a.json", request, answer=lambda r: sent.append(r) or {"ok": True, "result": {}},
               publish=lambda: [], change=tool.CHANGES["twelve_unit_unstated"])
    got = sent[0]
    assert not set(tool.UNSTATED) & set(got["interior"]["building"]) and "has_none" not in got["interior"]
    assert got["interior"]["building"] == {k: v for k, v in was["interior"]["building"].items() if k not in tool.UNSTATED}
    assert got["interior"]["building"]["occupancy_groups"] == was["interior"]["building"]["occupancy_groups"]
    assert {k: v for k, v in got["interior"].items() if k != "building"} == {
        k: v for k, v in was["interior"].items() if k not in ("building", "has_none")}
    assert {k: v for k, v in got.items() if k != "interior"} == {k: v for k, v in was.items() if k != "interior"}
    assert request.read_text(encoding="utf-8") == before


def _box_faces(x0, y0, x1, y1, z0=0.0, z1=10.0):
    """A box's level faces (its floor and roof) and its four walls, as a site description's faces."""
    floor = [[x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0]]
    roof = [[x, y, z1] for x, y, _ in floor]
    walls = [[[*floor[i][:2], z0], [*floor[(i + 1) % 4][:2], z0], [*floor[(i + 1) % 4][:2], z1], [*floor[i][:2], z1]]
             for i in range(4)]
    return [{"points": f} for f in [floor, roof, *walls]]


@pytest.mark.parametrize("shape", ["twelve_unit", "L", "U_narrow_notch"])
@pytest.mark.parametrize("source", ["finished_spots", "spot"])
def test_the_renders_spot_grades_stand_beside_every_wall_and_the_grade_plane_reads_them(shape, source):
    """GOD-241 review rounds 2 and 3: the renders' spot grades (render 40g) stood off the walls once, and the grade
    plane read none of them, which the grade line alone never showed. Each spot stands outside the building, within
    2 ft of a wall, and Ithaca's grade plane reads them all (no wall bare, none off), for the twelve-unit's request and
    an L and a U whose notch is 0.5 ft wide."""
    from shapely.geometry import Point
    from model_measurement.places.ithaca_city import measure
    if shape == "twelve_unit":
        request = json.loads(tool.BUILDINGS["twelve_unit_plain_spots"][0].read_text(encoding="utf-8"))
    else:
        boxes = ([(0, 0, 40, 10), (0, 10, 10, 30)] if shape == "L" else
                 [(0, 0, 30, 10), (0, 10, 14.75, 30), (15.25, 10, 30, 30)])
        request = {"site": {"buildings": [{"id": f"b{n}", "faces": _box_faces(*b)} for n, b in enumerate(boxes)],
                            "grade": {"source": "none", "points": []}}, "facts": {}}
    got = tool._spots(source)(request)
    spots = got["site"]["grade"]["points"]
    assert got["site"]["grade"]["source"] == source and got["facts"]["grade_from"] == source and spots
    from shapely.geometry import Polygon
    from shapely.ops import unary_union
    flat = [Polygon([(p[0], p[1]) for p in f["points"]]) for b in request["site"]["buildings"] for f in b["faces"]
            if max(p[2] for p in f["points"]) - min(p[2] for p in f["points"]) < 1e-6 and len(f["points"]) >= 3]
    plan = unary_union([g.buffer(0.01) for g in flat if g.is_valid and g.area > 0]).buffer(-0.01)
    assert not any(plan.buffer(-1e-6).contains(Point(x, y)) for x, y, _ in spots), spots
    if shape != "U_narrow_notch":       # a notch 0.5 ft wide is no wall the grade plane needs a spot for
        buildings = [{**b, "role": "building", "floor": None} for b in request["site"]["buildings"]]
        assert measure._grade_from_points(buildings, spots)[1] is None


def test_the_renders_spot_grades_refuse_a_building_with_no_level_face():
    """Round 3: a footprint with no level face gave no spot and no error, the answer then "Grade: not set"."""
    request = {"site": {"buildings": [{"id": "b", "faces": [{"points": [[0, 0, 0], [10, 0, 5], [10, 10, 5]]}]}]}}
    with pytest.raises(tool.CheckerFailed, match="no level faces"):
        tool._spots("spot")(request)


def _plan_request(*boxes):
    return {"site": {"buildings": [{"id": f"b{n}", "faces": _box_faces(*b)} for n, b in enumerate(boxes)]}, "facts": {}}


def test_the_renders_spot_grades_refuse_an_outline_with_no_wall_to_stand_beside():
    """Round 4: each refusal its own (a box 0.9 ft across has no wall longer than 1 ft; a notch 0.08 ft wide leaves no
    ground beside its walls), never a crash."""
    with pytest.raises(tool.CheckerFailed, match="no wall longer than 1 ft"):
        tool._spots("spot")(_plan_request((0, 0, 0.9, 0.9)))
    with pytest.raises(tool.CheckerFailed, match="no ground beside the wall"):
        tool._spots("spot")(_plan_request((0, 0, 30, 10), (0, 10, 14.96, 30), (15.04, 10, 30, 30)))


def test_the_renders_spot_grades_stand_on_the_outer_side_of_a_thin_wing():
    """Round 4: across a wing thinner than 1 ft, a wall's inward point lies beyond the wing's far face, outside the
    building, so only the ring's turn (oriented counter-clockwise) says which side is out: each spot stands on its own
    wall's outer side. (Shapely's buffered union gives this ring clockwise; orient turns it counter-clockwise.)"""
    from shapely.geometry import LineString, Point
    spots = tool._spots("spot")(_plan_request((0, 0, 20, 10), (0, 10, 0.8, 30)))["site"]["grade"]["points"]
    # the wing's two long walls, x = 0 and x = 0.8, from y = 10 to 30: one spot each, each on its own side
    beside = sorted(q[0] for q in spots if 12 < q[1] < 30 and q[0] < 3)
    assert beside == pytest.approx([-1.0, 1.8]), spots              # each 1 ft out from its own wall
