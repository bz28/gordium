"""The real permit models' eval (test_data/permit_models/EVAL.md): each check request the add-in sent from a permit model
read in Revit 2027, in each pass (revit_request_<pass>.json), replays on today's checker to the answer recorded with it
(gordium_result_<pass>.yaml); each Setup fact the eval stated is the permit set's own (setup_facts.yaml: every fact
names statements of statements.yaml, and its quote is their words); every statement is graded once (grades.yaml), and
EVAL.md shows the grades and their totals as recorded. Plain code, no AI."""

from __future__ import annotations

import collections
import importlib.util
import json
import re
from pathlib import Path

import pytest
import yaml

REPO = Path(__file__).resolve().parents[4]
FOLDER = REPO / "test_data/permit_models"
_spec = importlib.util.spec_from_file_location("permit_model_eval", REPO / "apps/revit_addin/tools/evals/permit_model_eval.py")
tool = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(tool)

RECORDED = sorted((s, w) for s in tool.MODELS for w in tool.PASSES if (FOLDER / s / f"revit_request_{w}.json").exists())


def _words(text: str) -> str:
    return re.sub(r"\s+", " ", text).strip()


@pytest.mark.parametrize("slug", sorted(tool.MODELS))
def test_each_setup_fact_quotes_the_permit_sets_own_words(slug):
    statements = {s["id"]: _words(s["words"]) for s in
                  yaml.safe_load((FOLDER / slug / "statements.yaml").read_text(encoding="utf-8"))["statements"]}
    facts = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))
    assert facts["model"] == tool.MODELS[slug]
    for name, f in facts["facts"].items():
        cited = f["from"] if isinstance(f["from"], list) else [f["from"]]
        assert cited and all(c in statements for c in cited), (name, cited)
        for piece in _words(f["quote"]).split(" ... "):
            assert any(piece in statements[c] for c in cited), (name, piece)
    # a stand-in is said as one, never as the permit set's
    assert set(facts["stand_ins"]) == {"Gordium: Zone", "Gordium: Use"}
    assert all("stand" in v["why"] or "nearest" in v["why"] or "word for" in v["why"] for v in facts["stand_ins"].values())


LABELS = {"match", "real_finding", "code_changed", "gordium_bug", "cant_tell"}


@pytest.mark.parametrize("slug", sorted(tool.MODELS))
def test_every_statement_is_graded_once(slug):
    """grades.yaml grades each of the architect's statements once, in the key's order, with one of the eval's labels;
    a statement the Setup facts came from is graded as input (what Gordium was told), never as an agreement, and every
    statement a Setup fact cites is one of them."""
    statements = [s["id"] for s in
                  yaml.safe_load((FOLDER / slug / "statements.yaml").read_text(encoding="utf-8"))["statements"]]
    grades = yaml.safe_load((FOLDER / slug / "grades.yaml").read_text(encoding="utf-8"))
    assert grades["model"] == tool.MODELS[slug]
    assert [g["id"] for g in grades["grades"]] == statements
    for g in grades["grades"]:
        assert g["label"] in LABELS and g["agree"] in ("yes", "no", "input"), g["id"]
        assert g["gordium"].strip() and g["why"].strip(), g["id"]
        assert (g["agree"] == "yes") == (g["label"] == "match" and g["agree"] != "input") or g["agree"] == "input", g["id"]
        assert g["agree"] != "input" or g["label"] == "match", g["id"]
    facts = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))["facts"]
    cited = {c for f in facts.values() for c in (f["from"] if isinstance(f["from"], list) else [f["from"]])}
    inputs = {g["id"] for g in grades["grades"] if g["agree"] == "input"}
    assert inputs <= cited, inputs - cited
    # review round 1: a statement that gave a Setup fact and is still graded says which fact it gave
    for g in grades["grades"]:
        if g["id"] in cited and g["agree"] != "input":
            assert re.search(r"(supplied|supported) the Setup facts?", g["why"]), g["id"]


def test_eval_md_shows_every_grade_as_recorded():
    """EVAL.md's grade tables are grades.yaml's, rendered (permit_model_eval.py render): one row per statement."""
    text = (FOLDER / "EVAL.md").read_text(encoding="utf-8")
    assert tool.rendered(text) == text, "run: python apps/revit_addin/tools/evals/permit_model_eval.py render"
    for slug in tool.MODELS:
        assert f"<!-- grades:{slug} -->" in text


ORDER = ("365_connecticut", "422_auburn_ave", "385_rhode_island", "288_linwood_ave")     # EVAL.md's columns


def _grades(slug):
    return yaml.safe_load((FOLDER / slug / "grades.yaml").read_text(encoding="utf-8"))["grades"]


def test_eval_md_s_totals_are_the_grades():
    """Review round 2: EVAL.md's counts were typed by hand. Its short version and scorecard rows are the grades'."""
    text = (FOLDER / "EVAL.md").read_text(encoding="utf-8")
    graded = [g for s in ORDER for g in _grades(s) if g["agree"] != "input"]
    n = collections.Counter(g["label"] for g in graded)
    assert len(graded) == 63 and not n["match"] and not n["real_finding"]
    k = 64 - len(graded)
    assert (f"**So Gordium settles none of the {len(graded)} statements it could be graded on** (the other "
            f"{k} {'was' if k == 1 else 'were'} given to it whole as Setup answers). {n['cant_tell']} are \"can't tell\", "
            f"{n['gordium_bug']} are Gordium bugs and {n['code_changed']} is a code change since 2010.") in text
    agree = " | ".join(f"0 of {sum(g['agree'] != 'input' for g in _grades(s))}" for s in ORDER)
    assert f"| Agree | {agree} |" in text
    bugs = " | ".join(str(sum(g["label"] == "gordium_bug" for g in _grades(s))) for s in ORDER)
    assert f"| Gordium bugs among the grades | {bugs} |" in text
    inputs = " | ".join(str(sum(g["agree"] == "input" for g in _grades(s))) for s in ORDER)
    assert f"| Setup input | {inputs} |" in text


def test_a_rule_not_applicable_for_want_of_rooms_makes_its_row_a_bug():
    """The grades' own rule (each grades.yaml's header): a statement any of whose cited rules came back "not
    applicable: no spaces" or "no corridors" is a Gordium bug (review round 2: Europa's 1023.2 was graded can't tell)."""
    for slug in tool.MODELS:
        for g in _grades(slug):
            if re.search(r"not applicable: no (spaces|corridors)", g["gordium"]):
                assert g["label"] == "gordium_bug", (slug, g["id"])


def test_the_grades_cover_the_64_statements():
    n = sum(len(yaml.safe_load((FOLDER / s / "grades.yaml").read_text(encoding="utf-8"))["grades"]) for s in tool.MODELS)
    assert n == 64


@pytest.mark.parametrize("slug", sorted(tool.MODELS))
def test_the_check_requests_send_the_stated_facts_anyway(tmp_path, slug):
    facts = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))
    after = tool.check_request(slug, tmp_path, "after_setup")
    assert after["anyway"] is True and after["model"].endswith(f"{slug}_2027.rvt")
    assert after["marks"] == {**{k: v["value"] for k, v in facts["stand_ins"].items()},
                              **{k: v["value"] for k, v in facts["facts"].items()}}
    assert not set(after["marks"]) & set(facts.get("left_blank") or {})
    # as received: only the zone, without which nothing is sent; the same model, the same anyway
    received = tool.check_request(slug, tmp_path, "as_received")
    assert received == {**after, "marks": {"Gordium: Zone": facts["stand_ins"]["Gordium: Zone"]["value"]}}
    u = tool.upgrade_request(slug, tmp_path)
    assert u["marks"] == [] and u["save_as"].endswith(f"{slug}_2027.rvt") and u["model"].endswith(f"{slug}_original.rvt")


def test_an_offset_at_a_lines_start_keeps_that_line(tmp_path):
    """Review round 1: an offset at a line's start (the log's size before a request) dropped that line, so an
    as-received extract could take the after-Setup pass's line. At a line's start the line is kept; inside a line the
    rest of it is skipped."""
    log = tmp_path / "results.jsonl"
    lines = [{"what": "set_marks"}, {"what": "check_project", "file": "C:/t/x_2027.rvt", "n": 1},
             {"what": "check_project", "file": "C:/t/x_2027.rvt", "n": 2}]
    text = "".join(json.dumps(x) + "\n" for x in lines)
    log.write_text(text, encoding="utf-8", newline="\n")
    start = len((json.dumps(lines[0]) + "\n").encode("utf-8"))
    assert tool.first_line(log, "x", "check_project", start)["n"] == 1
    assert tool.first_line(log, "x", "check_project", start + 3)["n"] == 2
    assert tool.first_line(log, "x", "check_project", 0)["n"] == 1


def test_an_offset_from_before_the_log_rolled_over_reads_on_from_the_previous_file(tmp_path):
    """GOD-187: the add-in rolls the log over at its cap (results.previous.jsonl). An offset taken before a roll is
    past the new log's end: the previous file is read from it, then the whole log, so no pass's line is lost."""
    log = tmp_path / "results.jsonl"
    before = [{"what": "set_marks", "pad": "p" * 100}, {"what": "check_project", "file": "C:/t/x_2027.rvt", "n": 1}]
    text = "".join(json.dumps(x) + "\n" for x in before)
    (tmp_path / "results.previous.jsonl").write_text(text, encoding="utf-8", newline="\n")
    log.write_text(json.dumps({"what": "check_project", "file": "C:/t/x_2027.rvt", "n": 2}) + "\n", encoding="utf-8",
                   newline="\n")
    start = len((json.dumps(before[0]) + "\n").encode("utf-8"))
    assert start > log.stat().st_size
    assert [e.get("n") for e in tool.entries(log, start)] == [1, 2]
    assert tool.first_line(log, "x", "check_project", start)["n"] == 1
    assert [e["n"] for e in tool.entries(log, 0)] == [2]                 # no offset: the log alone, as before


def test_record_reads_the_answer_from_the_file_the_line_names(tmp_path):
    """GOD-187: the add-in keeps a check's whole answer in a file beside its workbook (the last 5 checks'), the line
    naming it (answer_file); the line's own answer is read only when it has no file. A file pruned since is refused,
    saying why, never read as no answer."""
    answer = {"which_code": {"code": "building_code", "why": "w"}, "summary": {"state": "review", "text": "t"},
              "egress": {"rows": [{"rule": "r", "outcome": "needs_review"}], "results": {"r": "needs_review"}}}
    kept = tmp_path / "check_1.answer.json"
    kept.write_text(json.dumps({"result": answer}), encoding="utf-8")
    entry = {"what": "check_project", "file": "C:/t/x_2027.rvt", "read_s": 1.0,
             "request": json.dumps({"site": {}, "facts": {}, "interior": {}}), "answer_file": str(kept)}
    out = tmp_path / "out"
    out.mkdir()
    other = json.loads(json.dumps(answer)); other["egress"]["rows"][0]["outcome"] = "pass"
    with pytest.raises(SystemExit, match="differs"):                   # the file's answer is what is compared
        tool.record(entry, "after_setup", out, replay=lambda request: other)
    assert tool.record(entry, "after_setup", out, replay=lambda request: answer)
    kept.unlink()
    with pytest.raises(SystemExit, match="answer file is gone.*last 5 checks"):
        tool.record(entry, "after_setup", out, replay=lambda request: answer)


def test_a_replay_that_differs_writes_nothing(tmp_path):
    """Review round 4: extract wrote the request and the read record before comparing the replay with Revit's answer.
    A replay that differs now writes no file; one that matches writes all three."""
    answer = {"which_code": {"code": "building_code", "why": "w"}, "summary": {"state": "review", "text": "t"},
              "egress": {"rows": [{"rule": "r", "outcome": "needs_review"}], "results": {"r": "needs_review"}}}
    entry = {"what": "check_project", "file": "C:/t/x_2027.rvt", "read_s": 1.0,
             "request": json.dumps({"site": {}, "facts": {}, "interior": {}}), "answer": json.dumps({"result": answer})}
    other = json.loads(json.dumps(answer)); other["egress"]["rows"][0]["outcome"] = "pass"
    with pytest.raises(SystemExit):
        tool.record(entry, "after_setup", tmp_path, replay=lambda request: other)
    assert not list(tmp_path.iterdir())
    tool.record(entry, "after_setup", tmp_path, replay=lambda request: answer)
    assert sorted(p.name for p in tmp_path.iterdir()) == ["gordium_result_after_setup.yaml", "revit_read_after_setup.yaml",
                                                         "revit_request_after_setup.json"]


def test_replay_takes_added_rules_and_refuses_a_changed_one():
    """`replay` records a newer checker's answer to the committed request only where the checker added rules (merge
    train 5 added five, 2026-12-02); a recorded rule whose outcome or the code decision changed is refused, to be looked
    at and explained first."""
    old = {"which_code": {"code": "building_code", "why": "w"},
           "egress_rows": {"a": {"needs_review": 2}}, "egress_results": {"a": "needs_review"}}
    added = json.loads(json.dumps(old))
    added["egress_rows"]["b"] = {"pass": 1}
    added["egress_results"]["b"] = "pass"
    assert tool.changes(old, added) == (["egress_rows: b added: {'pass': 1}", "egress_results: b added: pass"], [])
    kinder = json.loads(json.dumps(old))
    kinder["egress_rows"]["a"] = {"pass": 2}
    assert tool.changes(old, kinder)[1] == ["egress_rows: a: {'needs_review': 2} -> {'pass': 2}"]
    other = json.loads(json.dumps(old))
    other["which_code"]["code"] = None
    assert tool.changes(old, other)[1][0].startswith("which_code:")


def test_eval_md_s_reader_findings_are_in_the_read_inside_records():
    """What EVAL.md says the reader missed is the read-inside records' (revit_read_inside.yaml), never the log alone
    (review round 1: traceability)."""
    def inside(slug):
        return yaml.safe_load((FOLDER / slug / "revit_read_inside.yaml").read_text(encoding="utf-8"))
    assert inside("365_connecticut")["rooms_not_read"] == ["19 Rooms are unplaced, not enclosed or redundant"]
    assert inside("385_rhode_island")["rooms_not_read"] == ["6 Rooms are unplaced, not enclosed or redundant"]
    assert inside("422_auburn_ave")["rooms_not_read"][0].startswith("No rooms are drawn")
    assert inside("288_linwood_ave")["rooms_not_read"] == [] and inside("288_linwood_ave")["unknown_spaces"] == 45
    for slug, n in (("365_connecticut", 3), ("422_auburn_ave", 2), ("288_linwood_ave", 3)):   # sketched stairs
        assert any(line.startswith(f"{n} Stairs elements are each another element") for line in inside(slug)["stairs_not_read"])
        assert any(line.startswith("stairs: 0 component stairs") for line in inside(slug)["revit_layer_stairs"])
    ri = inside("385_rhode_island")
    assert any(line.startswith("stairs: 7 component stairs") for line in ri["revit_layer_stairs"])
    assert any("riser 7.145833 in, tread 8.5 in, risers 18" in line for line in ri["revit_layer_stairs"])
    assert ri["stairs_not_read"][0].startswith("Gordium: These are all the stairs is not set")


SENT_AS = {"Gordium: Occupancy groups": ("occupancy_groups", "building"),
           "Gordium: Sprinkler system": ("sprinkler_system", "building"),
           "Gordium: Project work": ("existing_building_work", "building"),
           "Gordium: Change of occupancy": ("change_of_occupancy", "building"),
           "Gordium: Existing building method": ("existing_building_method", "building"),
           "Gordium: Shared exits or corridors": ("shared_exits_or_corridors", "building"),
           "Gordium: Stories above grade plane": ("stories_above_grade_plane", "building"),
           "Gordium: Stories": ("stories", "facts")}

NO_ROOMS = ("365_connecticut", "422_auburn_ave", "385_rhode_island")


NO_ROOM_READ = "no room is read from this model"
# rules bug 1 hid in every model with no room read, after Setup: Europa's A-2 sprinklers (the requirement 903.2.1.2
# item 3 makes on its second floor), the exit enclosure's rating the architect answered, and a corridor rule
BUG_1_RULES = ("general.bc_903_2_1_2_group_a2_sprinklers", "general.bc_1023_2_exit_enclosure_walls_rating",
               "general.bc_table_716_1_2__corridors")


def test_bug_1_is_fixed_as_graded(replay):
    """EVAL.md's bug 1, fixed by #393 (merge train 6): no rule comes back "not applicable" for want of rooms. In each
    model whose rooms aren't read, the 42 rules after Setup (26 over spaces, 16 over corridors) and 16 as received that
    were hidden need review, saying no room is read, and each is in the pane. The 42 were graded again (grades.yaml's
    rule for bug 1, EVAL.md)."""
    slug, which, _, result = replay
    rows = result["egress"]["rows"]
    assert not [r["rule"] for r in rows if r["outcome"] == "not_applicable"
                and r.get("reason") in ("no spaces", "no corridors")]
    unread = [r for r in rows if (r.get("reason") or "").startswith(NO_ROOM_READ)]
    if slug not in NO_ROOMS:
        assert not unread
        return
    # 42 + 4 rules over spaces already needing review after Setup; 16 + 28 as received
    assert len({r["rule"] for r in unread}) == (46 if which == "after_setup" else 44)
    assert {r["outcome"] for r in unread} == {"needs_review"}
    shown = {i.get("rule"): i.get("status") for i in result["view"]["items"]}
    assert all(shown.get(r["rule"]) == "needs_review" for r in unread)
    for rule in BUG_1_RULES[1:] if which == "as_received" else BUG_1_RULES:
        assert rule in {r["rule"] for r in unread}, rule
    assert shown.get("general.bc_903_2_1_2_group_a2_sprinklers") == "needs_review"


@pytest.mark.parametrize("slug", sorted(tool.MODELS))
def test_no_committed_record_holds_a_path_of_the_laptops(slug):
    """Review round 2: every committed record of a model, the read records too, not only the requests."""
    for path in sorted((FOLDER / slug).glob("revit_*")) + sorted((FOLDER / slug).glob("gordium_result_*")):
        text = path.read_text(encoding="utf-8")
        assert "Users" not in text and "AppData" not in text and "benja" not in text, path.name


def test_every_model_is_recorded_in_both_passes():
    assert RECORDED == sorted((s, w) for s in tool.MODELS for w in tool.PASSES)


@pytest.fixture(scope="module", params=RECORDED, ids=lambda p: f"{p[0]}-{p[1]}")
def replay(request):
    slug, which = request.param
    sent = json.loads((FOLDER / slug / f"revit_request_{which}.json").read_text(encoding="utf-8"))
    return slug, which, sent, tool.answer(sent)


def test_the_recorded_request_replays_to_the_recorded_answer(replay):
    slug, which, _, result = replay
    recorded = yaml.safe_load((FOLDER / slug / f"gordium_result_{which}.yaml").read_text(encoding="utf-8"))
    got = tool.digest(result)
    # each part that differs, by name (CI's Linux parts differed from the Windows recording on Europa: say where)
    differs = {f"{k}/{kk}": {"recorded": recorded[k].get(kk), "now": got[k].get(kk)}
               for k in got for kk in sorted(set(got[k]) | set(recorded.get(k) or {}))
               if isinstance(got[k], dict) and got[k].get(kk) != (recorded.get(k) or {}).get(kk)}
    assert got == recorded, json.dumps(differs, ensure_ascii=False)[:3000]


ENCLOSED_CARD = "enclosed_areas"         # design_checker.panel_data.ENCLOSED_KEY: the one card for areas with no Room


def test_linwood_s_enclosed_areas_are_counted_as_eval_md_says(replay):
    """EVAL.md (merge train 7, #406): after Setup, Linwood's rows about its enclosed areas with no Room all have the
    one card; the rules over spaces and corridors repeat once a story (68 rows: 17 rules x 4 stories, 2 of the rules the
    Existing Building Code's), and
    BO107.2.3's change-of-occupancy ceiling height once an area (45 rows). Skeptic A, train 7: the doc first said every
    row repeats once a story."""
    slug, which, _, result = replay
    if (slug, which) != ("288_linwood_ave", "after_setup"):
        return
    carded = [i for i in result["view"]["items"]
              if any(c.get("key") == ENCLOSED_CARD for c in i.get("causes") or [])]
    grouped = [i for i in carded if "(enclosed areas)" in i["id"]]       # a story's part (as a corridor too)
    per_area = [i for i in carded if i not in grouped]
    assert (len(carded), len(grouped), len(per_area)) == (113, 68, 45)
    assert {i.get("rule") for i in per_area} == {"general.bo107_2_3_occupancy_room_ceiling_height"}
    # 2 of the 17 rules are the Existing Building Code's (round 2: the doc first called all 17 the Building Code's)
    assert sorted({i["rule"] for i in grouped if i["rule"].startswith("general.ebc_")}) == [
        "general.ebc_804_6_1_1_two_egress_doorways", "general.ebc_804_8_dead_end_corridors"]
    text = (FOLDER / "EVAL.md").read_text(encoding="utf-8")
    assert "(68 rows after Setup: 17 rules, 2 of them the Existing Building Code's 804.6.1.1 and 804.8" in text
    assert "(45 rows)" in text and "All 113 rows have the one card" in text


def test_the_recorded_request_is_only_gordiums_read(replay):
    """What is committed is what the add-in sent the checker (the site, the facts, the interior), sent anyway with the
    Setup facts: never a file path of the laptop's, and the facts as setup_facts.yaml states them."""
    slug, which, sent, _ = replay
    assert set(sent) == {"id", "cmd", "protocol", "site", "facts", "interior"}
    text = json.dumps(sent)
    assert "C:\\\\" not in text and "Users" not in text
    facts = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))
    assert sent["facts"]["zone"] == facts["stand_ins"]["Gordium: Zone"]["value"]
    if which == "as_received":          # nothing of the Setup facts: what Gordium knows on its own
        assert "use" not in sent["facts"]
        assert not sent["interior"].get("building") and "stories" not in sent["facts"]
        return
    assert sent["facts"]["use"] == facts["stand_ins"]["Gordium: Use"]["value"]
    # every Setup fact as the add-in sent it (review round 3: only the groups and sprinklers were checked)
    words = {"None": "none", "Existing building work": True, "Work area": "work_area"}
    building = sent["interior"]["building"]
    for mark, f in facts["facts"].items():
        key, where = SENT_AS[mark]
        value = ([g.strip() for g in f["value"].split(",")] if mark == "Gordium: Occupancy groups"
                 else words.get(f["value"], f["value"]) if isinstance(f["value"], str) else f["value"])
        assert (sent["facts"] if where == "facts" else building)[key] == value, mark
    # review round 4: and nothing the eval left blank (only what setup_facts.yaml states is sent)
    stated = {SENT_AS[m] for m in facts["facts"]}
    assert set(building) == {key for key, where in stated if where == "building"}
    assert ("stories" in sent["facts"]) == ("Gordium: Stories" in facts["facts"])


# ---- GOD-185: a law dropped from the check is never recorded ---------------------------------------------------

SLUG, WHICH = "422_auburn_ave", "after_setup"        # the quickest model to check (about 9 s)


def _copy_of_the_model(tmp_path, monkeypatch) -> Path:
    import shutil
    shutil.copytree(FOLDER / SLUG, tmp_path / SLUG)
    monkeypatch.setattr(tool, "FOLDER", tmp_path)
    return tmp_path / SLUG


def _before(folder: Path) -> dict:
    return {p.name: p.read_bytes() for p in sorted(folder.iterdir()) if p.is_file()}


def test_replay_with_a_law_dropped_stops_and_writes_nothing(tmp_path, monkeypatch, capsys):
    """The Building Code's certificate removed (its path a file that isn't there, in a temporary copy of the model's
    records), and the republish replay makes first doing nothing (as when the checkout is pulled under the run):
    the answer is short of that law, so replay stops naming it and why, and no record changes."""
    from rule_format import published
    from rule_format.place import place
    from rule_format.rulebook import REPO as CODE
    folder = _copy_of_the_model(tmp_path, monkeypatch)
    before = _before(folder)
    building = next(f for f, _ in place(CODE / "regulations/jurisdictions/new_york/ithaca_city").inherited_rulebooks()
                    if f.name == "new_york_state_building")
    real = published.certificate_path
    gone = tmp_path / "removed" / "general.published.json"
    monkeypatch.setattr(published, "certificate_path", lambda f, b: gone if Path(f) == building else real(f, b))
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: [])
    with pytest.raises(SystemExit) as stopped:
        tool.main(["replay", SLUG, WHICH])
    said = str(stopped.value)
    assert said.startswith("Stopped, nothing written") and "new_york/new_york_state_building" in said
    assert "no certificate at" in said
    assert _before(folder) == before and not gone.exists()


def test_replay_and_extract_publish_first_and_stop_when_a_law_cant_be(tmp_path, monkeypatch):
    """As goldens does: every certificate made current before anything is replayed; a law that can't be published
    stops the tool before the checker is asked, and nothing is written."""
    from rule_format import published
    folder = _copy_of_the_model(tmp_path, monkeypatch)
    before = _before(folder)
    asked, published_ = [], []
    monkeypatch.setattr(tool, "answer", lambda request: asked.append(request) or {})
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: published_.append(missing_only)
                        or ["new_york/new_york_state_building: refused"])
    log = tmp_path / "results.jsonl"
    log.write_text("", encoding="utf-8")
    for argv in (["replay", SLUG, WHICH], ["extract", SLUG, str(log), WHICH]):
        with pytest.raises(SystemExit, match="a law can't be published.*new_york_state_building: refused"):
            tool.main(argv)
    assert published_ == [False, False] and asked == [] and _before(folder) == before


def test_extract_refuses_an_answer_revit_got_short_of_a_law(tmp_path):
    """Revit's own worker can drop a law (its checkout pulled while Revit is open): the answer it got lists the law,
    and extract writes nothing, even where today's replay is whole."""
    whole = {"which_code": {"code": "building_code", "why": "w"}, "summary": {"state": "review", "text": "t"},
             "egress": {"rows": [], "results": {}}}
    short = dict(whole, dropped_laws=[{"law": "new_york/new_york_state_building", "title": "Egress (NY Building)",
                                       "why": ["no certificate at x: run python -m rule_format publish"],
                                       "certificate": True}])
    entry = {"what": "check_project", "file": "C:/t/x_2027.rvt", "read_s": 1.0,
             "request": json.dumps({"site": {}, "facts": {}, "interior": {}}), "answer": json.dumps({"result": short})}
    with pytest.raises(SystemExit, match="the answer Revit got.*new_york_state_building.*no certificate at x"):
        tool.record(entry, "after_setup", tmp_path, replay=lambda request: whole)
    entry["answer"] = json.dumps({"result": whole})
    with pytest.raises(SystemExit, match="today's checker's answer"):
        tool.record(entry, "after_setup", tmp_path, replay=lambda request: short)
    assert not list(tmp_path.iterdir())


def test_rerecord_refuses_a_short_answer(tmp_path, monkeypatch):
    folder = _copy_of_the_model(tmp_path, monkeypatch)
    before = _before(folder)
    short = {"dropped_laws": [{"law": "new_york/new_york_state", "title": "Egress (NY Residential)", "why": ["stale"]}]}
    with pytest.raises(SystemExit, match="new_york/new_york_state.*stale"):
        tool.rerecord(SLUG, WHICH, replay=lambda request: short)
    assert _before(folder) == before
