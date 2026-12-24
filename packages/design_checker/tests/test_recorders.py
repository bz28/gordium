"""GOD-185: a law dropped from a check is never recorded as the checker's answer. The answer lists each law it couldn't
use, with why (`dropped_laws`), and every recorder refuses to write while that list isn't empty
(design_checker/recorders.py); an answer with every law used is as it was (no such key)."""

import json
import sys

import pytest
import yaml

from rule_format import published
from rule_format.place import place
from rule_format.rulebook import REPO

from design_checker import egress, recorders
from design_checker.check import check_site

sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
from test_measure import FACTS, box, lot  # noqa: E402

ITHACA = "regulations/jurisdictions/new_york/ithaca_city"
RESIDENTIAL = "new_york/new_york_state"
HOUSE = REPO / "test_data/interior_houses/1_ranch_compliant/house.yaml"


def _site():
    return {"units": "ft", "lot": lot([(0, 0), (60, 0), (60, 110), (0, 110)]),
            "buildings": [box(10, 25, 40, 75, 0, 30)], "problems": []}


def _without_the_residential_certificate(monkeypatch, tmp_path):
    folder, book = place(REPO / ITHACA).inherited_rulebooks()[0]
    assert f"{folder.parent.name}/{folder.name}" == RESIDENTIAL
    real = published.certificate_path
    monkeypatch.setattr(published, "certificate_path",
                        lambda f, b: tmp_path / "gone.json" if f == folder else real(f, b))


@pytest.fixture(scope="module")
def house():
    return yaml.safe_load(HOUSE.read_text(encoding="utf-8"))


def test_the_answer_lists_the_dropped_law_with_why(monkeypatch, tmp_path, house):
    """The Residential Code's certificate gone: the answer's `dropped_laws` names that law, its title and the reason
    (the certificate, by path), and says the frozen copy was why; the other laws aren't listed."""
    _without_the_residential_certificate(monkeypatch, tmp_path)
    result = check_site(_site(), dict(FACTS), interior=house)
    got = result[recorders.DROPPED]
    assert [d["law"] for d in got] == [RESIDENTIAL]
    assert got[0]["certificate"] is True and got[0]["title"].startswith("Egress")
    assert any("no certificate at" in w and "python -m rule_format publish" in w for w in got[0]["why"])
    assert recorders.dropped({"ok": True, "result": result}) == got       # found inside a worker's reply too
    with pytest.raises(SystemExit, match=f"Stopped, nothing written.*{RESIDENTIAL}.*no certificate at"):
        recorders.refuse_dropped({"ok": True, "result": result})


def test_an_answer_with_every_law_used_has_no_list_and_is_recorded(house):
    """Every law used (each certificate current): no `dropped_laws` key at all, so every answer recorded before is
    unchanged (goldens --check stays clean), and a recorder goes on."""
    assert not published.ensure(missing_only=True)
    result = check_site(_site(), dict(FACTS), interior=house)
    assert recorders.DROPPED not in result
    recorders.refuse_dropped(result)
    assert recorders.refusal(result) is None


def test_a_law_dropped_while_no_rooms_are_drawn_is_listed_too(monkeypatch, tmp_path):
    """No interior yet (the law waits): a law that can't be used is still listed, never hidden behind waiting."""
    _without_the_residential_certificate(monkeypatch, tmp_path)
    found = egress.laws(ITHACA)
    got = egress.check(found, None, {"dwelling_units": 1}, {"use": {"one_family_detached"}})
    assert [d["law"] for d in got.get(recorders.DROPPED) or []] == [RESIDENTIAL]


def test_a_law_left_out_in_setup_is_not_dropped(monkeypatch, tmp_path, house):
    """A law the architect chose not to check (Setup) isn't a law dropped: it says it wasn't checked, by choice."""
    _without_the_residential_certificate(monkeypatch, tmp_path)
    found = egress.laws(ITHACA)
    got = egress.check(found, house, {"dwelling_units": 1}, {"use": {"one_family_detached"}}, chosen=set())
    assert recorders.DROPPED not in got


def test_dropped_finds_every_listed_law_once_anywhere_in_a_recording():
    a = {"law": "x/a", "title": "A", "why": ["stale"]}
    b = {"law": "x/b", "title": "B", "why": ["no rulebook"]}
    recording = [{"reply": {"result": {recorders.DROPPED: [a]}}}, {"reply": {"result": {recorders.DROPPED: [a, b]}}},
                 {"reply": {"result": {"rows": []}}}]
    assert recorders.dropped(recording) == [a, b]
    assert recorders.dropped({"rows": [], recorders.DROPPED: []}) == []
    # a list that can't be read counts as a law dropped, never as an answer with every law used
    assert recorders.dropped({recorders.DROPPED: "x"})[0]["law"] == "?"
    words = recorders.refusal(recording, "the session")
    assert words.startswith("Stopped, nothing written: the session is short of a whole law")
    assert "The rules of A (x/a) weren't used: stale." in words and "The rules of B (x/b) weren't used: no rulebook." in words


def test_publish_first_stops_with_the_law_that_cant_be_published():
    asked = []
    recorders.publish_first(lambda: asked.append(1) or [])
    with pytest.raises(SystemExit, match="a law can't be published.*x/a: refused"):
        recorders.publish_first(lambda: ["x/a: refused"])
    assert asked == [1]


def test_goldens_write_refuses_an_answer_short_of_a_law(monkeypatch):
    """`goldens --write` (after it publishes): a case whose answer lists a law dropped stops the write; nothing is
    written."""
    from design_checker import goldens
    short = {"rows": [], recorders.DROPPED: [{"law": RESIDENTIAL, "title": "Egress", "why": ["stale"]}]}
    wrote = []
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: [])
    monkeypatch.setattr(goldens, "law_listings", lambda: {})
    monkeypatch.setattr(goldens, "run", lambda only, listings: {"a": json.dumps({"rows": []}), "b": json.dumps(short)})
    monkeypatch.setattr(goldens, "write", lambda texts, listings=None: wrote.append(texts))
    with pytest.raises(SystemExit, match=f"a golden answer is short of a whole law.*{RESIDENTIAL}.*stale"):
        goldens.main(["--write"])
    assert wrote == []


def test_permit_sheets_refuse_a_check_short_of_a_law(house):
    """The sheets' one way in (permit_sheets.source.checked): a check that lists a law dropped gives no sheets."""
    from permit_sheets.source import checked
    from permit_sheets.words import Refused
    short = {"egress": {}, "view": {}, recorders.DROPPED: [{"law": RESIDENTIAL, "title": "Egress", "why": ["stale"]}]}
    with pytest.raises(Refused, match=f"the check is short of a whole law.*{RESIDENTIAL}.*stale"):
        checked(lambda: short, house)


def test_the_seed_session_recorder_keeps_no_session_with_an_answer_short_of_a_law(monkeypatch, tmp_path):
    """Review round 1: `replay --record-seed` publishes first, and a worker answer listing a law dropped stops it
    and removes the session it was recording (the recorder writes each exchange as it goes)."""
    from design_checker import replay
    from design_checker import rhino_logic

    class Worker:
        def kill(self):
            pass

        def wait(self, timeout=None):
            pass

    class Sends:
        def put(self, x):
            pass
    asked = []
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: asked.append("publish") or [])
    monkeypatch.setattr(replay.subprocess, "Popen", lambda *a, **k: Worker())
    # record_seed reads rhino_logic's own names (the facade refuses a setattr: its __dict__, for this test only)
    monkeypatch.setitem(vars(rhino_logic), "pipes", lambda worker: (Sends(), None))
    monkeypatch.setitem(vars(rhino_logic), "exchange", lambda sends, lines, request, *a, **k: asked.append(request["cmd"]) or
                        {"id": request["id"], "ok": True, "result": {
                                                                     recorders.DROPPED: [{"law": RESIDENTIAL,
                                                                                          "title": "Egress",
                                                                                          "why": ["stale"]}]}})
    folder = tmp_path / "session"
    with pytest.raises(SystemExit, match=f"the worker's answer to options is short of a whole law.*{RESIDENTIAL}"):
        replay.record_seed(folder)
    assert asked == ["publish", "options"] and not folder.exists()


def test_the_call_session_recorder_writes_no_call_holding_an_answer_short_of_a_law(monkeypatch, tmp_path):
    from design_checker import call_session
    asked = []
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: asked.append("publish") or [])
    monkeypatch.setattr(call_session.subprocess, "run", lambda *a, **k: type("Done", (), {"returncode": 0})())
    call = {"fn": "x.y", "args": [], "answer": {recorders.DROPPED: [{"law": RESIDENTIAL, "title": "Egress",
                                                                     "why": ["stale"]}]}}
    monkeypatch.setattr(call_session, "keep", lambda lines: ([call], {"x.y": 1}))
    target = tmp_path / "calls.jsonl"
    with pytest.raises(SystemExit, match=f"a recorded call is short of a whole law.*{RESIDENTIAL}.*stale"):
        call_session.record(target)
    assert asked == ["publish"] and not target.exists()
