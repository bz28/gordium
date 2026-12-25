"""GOD-185 part 3: the worker publishes an out-of-date law certificate again in the background
(rule_format/revalidation.py). Meanwhile the answer says so plainly, the law's rules unused (one needs-review item,
never a pass); the next check once it is done has the law's full rows; a re-validation that fails keeps saying review
with why and isn't started again for the same failure; two checks racing start one publish."""

import json
import os
import sys
import threading
from pathlib import Path

import pytest
import yaml

from rule_format import published, revalidation
from rule_format.place import place
from rule_format.rulebook import REPO

from design_checker import egress, present, recorders
from design_checker.check import check_site

sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
from test_measure import FACTS, box, lot  # noqa: E402

ITHACA = "regulations/jurisdictions/new_york/ithaca_city"
RESIDENTIAL = "new_york/new_york_state"
HOUSE = REPO / "test_data/interior_houses/1_ranch_compliant/house.yaml"
PASSING = {present.MET, present.COMPLIES}


def _site():
    return {"units": "ft", "lot": lot([(0, 0), (60, 0), (60, 110), (0, 110)]),
            "buildings": [box(10, 25, 40, 75, 0, 30)], "problems": []}


@pytest.fixture(scope="module")
def house():
    return yaml.safe_load(HOUSE.read_text(encoding="utf-8"))


def _mine(result):
    return [i for i in result["view"]["items"] if i["group"] == present.LAW_GROUP and i.get("law_key") == RESIDENTIAL]


class _Disk:
    """The Residential Code's certificate out of date (it reads as missing: its path sent to a file that isn't there)
    until the fake publish puts it back; `ensure` is published.ensure's stand-in, held until `go` is set, counted."""

    def __init__(self, monkeypatch, tmp_path, refuse=None):
        self.folder, self.book = place(REPO / ITHACA).inherited_rulebooks()[0]
        assert f"{self.folder.parent.name}/{self.folder.name}" == RESIDENTIAL
        self.stale, self.go, self.calls, self.refuse = True, threading.Event(), [], refuse
        real = published.certificate_path
        monkeypatch.setattr(published, "certificate_path",
                            lambda f, b: tmp_path / "gone.json" if self.stale and f == self.folder else real(f, b))
        monkeypatch.setattr(published, "ensure", self.ensure)
        monkeypatch.setattr(published, "published_folders", lambda repo=REPO: [(self.folder, self.book)])

    def ensure(self, missing_only=False):
        self.calls.append(1)
        assert self.go.wait(30)
        if self.refuse:
            return [f"{published._shown(self.book)}: {self.refuse}"]
        self.stale = False
        return []


@pytest.fixture
def worker():
    """Re-validation on, as `python -m design_checker serve` turns it on; off and finished afterwards."""
    with revalidation._lock:
        revalidation._state.update(on=True, failed={}, files=None, changed=None, looked=None, pending=set(), asked={},
                                   held=None)
    yield
    revalidation.stop()
    assert revalidation.wait(30)
    with revalidation._lock:
        revalidation._state.update(failed={}, files=None, changed=None, looked=None, pending=set(), asked={}, held=None)


def test_an_out_of_date_certificate_is_published_again_and_the_next_check_has_the_full_rows(monkeypatch, tmp_path,
                                                                                            house, worker):
    full = _mine(check_site(_site(), dict(FACTS), interior=house))
    assert len(full) > 1 and any(i["status"] in PASSING for i in full)      # the rows a current certificate gives
    disk = _Disk(monkeypatch, tmp_path)
    during = check_site(_site(), dict(FACTS), interior=house)
    mine = _mine(during)
    # meanwhile: one needs-review item saying so plainly, no row of this law at all (so none passes)
    assert [(i["name"], i["status"]) for i in mine] == [("Egress rules: being re-validated", present.REVIEW)]
    assert mine[0]["reason"].startswith("Rules being re-validated: review for now.")
    assert "Run the check again in a few minutes" in mine[0]["reason"] and "no certificate at" in mine[0]["reason"]
    assert "run python -m rule_format publish" not in mine[0]["reason"]         # the worker is already publishing
    # and the pane's line under the verdict says what to do (Revit CodeBookRun.DownOf reads `down`)
    assert mine[0]["down"] == egress.REVALIDATING_DOWN == "its rules are being re-validated; run the check again in a few minutes"
    # still a dropped law: no recorder keeps it as the checker's answer
    dropped = during[recorders.DROPPED]
    assert [(d["law"], d.get("revalidation")) for d in dropped] == [(RESIDENTIAL, revalidation.RUNNING)]
    disk.go.set()
    assert revalidation.wait(30)
    after = _mine(check_site(_site(), dict(FACTS), interior=house))
    assert after == full and disk.calls == [1]                               # the full rows, from one publish
    assert recorders.DROPPED not in check_site(_site(), dict(FACTS), interior=house)


def test_a_check_while_re_validating_passes_nothing_of_that_law_even_waiting_on_rooms(monkeypatch, tmp_path, worker):
    """No interior yet (the law waits): the law is still listed dropped, being re-validated, never calm or passing."""
    disk = _Disk(monkeypatch, tmp_path)
    found = egress.laws(ITHACA)
    law = next(x for x in found["laws"] if x["key"] == RESIDENTIAL)
    assert law["rules"] == [] and law["revalidation"] == {"state": revalidation.RUNNING}
    got = egress.check(found, None, {"dwelling_units": 1}, {"use": {"one_family_detached"}})
    assert [d["law"] for d in got[recorders.DROPPED]] == [RESIDENTIAL]
    assert all(i["status"] not in PASSING for i in got["items"] if i.get("law_key") == RESIDENTIAL)
    disk.go.set()


def test_a_failed_re_validation_keeps_saying_review_with_why_and_is_not_started_again(monkeypatch, tmp_path, house,
                                                                                      worker):
    disk = _Disk(monkeypatch, tmp_path, refuse="R310.2.1's formula names a measure that isn't defined")
    check_site(_site(), dict(FACTS), interior=house)           # finds it stale: the publish starts, then is refused
    disk.go.set()
    assert revalidation.wait(30)
    for _ in range(2):                                         # the same failure: said, never published again
        mine = _mine(check_site(_site(), dict(FACTS), interior=house))
        assert [(i["name"], i["status"]) for i in mine] == [("Egress rules", present.REVIEW)]
        assert "couldn't be validated (" in mine[0]["reason"] and "Review this law yourself" in mine[0]["reason"]
        assert "R310.2.1's formula names a measure that isn't defined" in mine[0]["reason"]
        assert revalidation.wait(0) and disk.calls == [1]


def test_a_law_still_not_current_after_a_publish_that_said_nothing_is_failed_not_restarted(monkeypatch, tmp_path,
                                                                                            house, worker):
    """A certificate whose problem no publish fixes and ensure() says nothing of (one holding no usable result: stale()
    doesn't look at it): failed with its own problems, never a publish started at every check."""
    disk = _Disk(monkeypatch, tmp_path)
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: disk.calls.append(1) or [])
    check_site(_site(), dict(FACTS), interior=house)
    assert revalidation.wait(30)
    for _ in range(2):
        mine = _mine(check_site(_site(), dict(FACTS), interior=house))
        assert mine[0]["name"] == "Egress rules" and "couldn't be validated (" in mine[0]["reason"]
        assert "no certificate at" in mine[0]["reason"] and disk.calls == [1]
    # and tried again later, never failed for good: a file no watch counts (an Office owner file a certificate lists,
    # GOD-191) can make it so and go again unseen (skeptic round of #653)
    key = revalidation._key(disk.folder, disk.book)
    assert revalidation._state["failed"][key][1] < float("inf")
    monkeypatch.setattr(revalidation, "_now", lambda: revalidation.time.monotonic() + 10 ** 6)
    disk.stale = False
    assert len(_mine(check_site(_site(), dict(FACTS), interior=house))) > 1


def _watching(monkeypatch, tmp_path):
    """The worker's watched folders made in tmp_path (packages/, regulations/, docs/research/), noted as start() notes
    them, looked at again at every ask (LOOKED_S 0)."""
    root = tmp_path / "repo"
    code = root / "packages/model_measurement/model_measurement/plugin_measuring.py"   # one imported only at a check
    law = root / "regulations/jurisdictions/new_york/new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml"
    for f, real in ((code, REPO / "packages/model_measurement/model_measurement/plugin_measuring.py"),
                    (law, REPO / "regulations/jurisdictions/new_york/new_york_state/records/"
                                 "rcnys_rules_appendix_bo_can_tighten.yaml"), (root / "docs/research/a.md", None)):
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_bytes(real.read_bytes() if real else b"# A\n")     # the real bytes: the certificates are of them
    monkeypatch.setattr(revalidation, "REPO", root)
    monkeypatch.setattr(revalidation, "LOOKED_S", 0.0)
    files = revalidation._files_now()
    assert len(files) == 3
    with revalidation._lock:
        # the certificates' files held against the real repo's, as the worker started with them (status: `hashes`)
        revalidation._state.update(files=files, held=_real_files())
    return root, code, law


_REAL: dict = {}


def _real_files() -> dict:
    if not _REAL:
        _REAL.update(revalidation.watched.files_now())
    return dict(_REAL)


def test_once_gordiums_files_change_on_disk_nothing_is_published_and_every_law_says_restart(monkeypatch, tmp_path,
                                                                                           house, worker):
    """The worker holds the code it loaded and law files it read once (records kept in lru_caches, a place's settings,
    files read at import); a publish validates the files on disk now. Once any of them changes (a pull while Revit is
    open: code, a law's records, a research report), nothing is published, and every law is dropped, its certificate
    current or not: one needs-review item saying to restart, never its rows. Zoning refuses the check the same way."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    disk.go.set()
    first = _mine(check_site(_site(), dict(FACTS), interior=house))   # the files as it started: published
    assert first[0]["name"] == "Egress rules: being re-validated"
    assert revalidation.wait(30) and disk.calls == [1]
    assert len(_mine(check_site(_site(), dict(FACTS), interior=house))) > 1
    law.write_text("- id: r310\n  verdict: stricter\n", encoding="utf-8")        # the pull: a records file only
    for stale in (False, True):                                    # its certificate current, then out of date again
        disk.stale = stale
        found = egress.laws(ITHACA)["laws"]
        assert all(x["rules"] == [] and x["revalidation"]["state"] == revalidation.CHANGED for x in found)
        # FilesChanged: the worker's answer says "restart" beside the words (GOD-189: Revit restarts its worker)
        with pytest.raises(revalidation.FilesChanged, match=r"^Gordium's files changed after it started: close and "
                                                            r"reopen Revit \(or Rhino\) to check with them\. The zoning "
                                                            r"rules .*can_tighten"):
            check_site(_site(), dict(FACTS), interior=house)
        assert revalidation.wait(0) and disk.calls == [1]          # never published from files it doesn't hold
    mine = egress._law_items({**found[0], "short": "Egress"}, None, {}, {}, [], {})
    assert [(i["name"], i["status"]) for i in mine] == [("Egress rules: restart to use them", present.REVIEW)]
    assert mine[0]["reason"].startswith("Gordium's files changed after it started: close and reopen Revit (or Rhino) to "
                                        "check with them. ")
    assert "can_tighten" in mine[0]["reason"]
    assert mine[0]["down"] == "Gordium's files changed after it started; close and reopen Revit or Rhino to check with them"


def test_a_refusal_because_the_files_changed_says_restart_in_the_answer_and_no_other_does(monkeypatch):
    """GOD-189: the Revit add-in restarts its worker on the answer's "restart" field, never on its words: the worker
    says it for FilesChanged (zoning's refusal once Gordium's files changed) and for no other refusal, the words as
    they were."""
    from design_checker import __main__ as worker_main
    request = {"id": 4, "cmd": "check_site", "protocol": "1.4"}
    for raised, restart in ((revalidation.FilesChanged(revalidation.RESTART_WORDS + ". The zoning rules weren't used"),
                             {"restart": revalidation.CHANGED}),
                            (ValueError("facts: zone is missing"), {})):
        def refuse(request, step, raised=raised):
            raise raised
        monkeypatch.setitem(worker_main.NEW, "check_site", refuse)
        assert worker_main.answer(request) == {"id": 4, "ok": False, "error": str(raised), **restart}


@pytest.mark.parametrize("edit", ["code", "research"])
def test_an_edit_of_its_code_or_a_research_report_says_restart_too(monkeypatch, tmp_path, worker, edit):
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    assert revalidation.status(disk.folder, disk.book, []) is None
    (code if edit == "code" else root / "docs/research/a.md").write_text("new = 22\n", encoding="utf-8")
    assert revalidation.status(disk.folder, disk.book, [])["state"] == revalidation.CHANGED
    disk.go.set()


def test_what_python_and_the_tools_write_beside_the_files_never_says_restart(monkeypatch, tmp_path, worker):
    """Its own writes never trip it: compiled code (a __pycache__ folder, a .pyc beside its source), pytest's cache, the
    certificates a publish writes and their temporary files, the publishing lock, the tests."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    law_folder = root / "regulations/jurisdictions/new_york/new_york_state"
    for f in (code.parent / "__pycache__/plugin_measuring.cpython-314.pyc", code.with_suffix(".pyc"),
              root / "packages/.pytest_cache/v/cache/nodeids", root / "packages/model_measurement/tests/test_x.py",
              law_folder / "7_published_rulebooks/general.published.json",
              law_folder / "7_published_rulebooks/.general.published.json.123.tmp",
              root / "regulations/jurisdictions/.publishing.lock", root / "packages/x.egg-info/PKG-INFO"):
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_bytes(b"written")
    assert revalidation.status(disk.folder, disk.book, []) is None
    assert revalidation.changed_since_start() == []
    code.write_text("old = 2\n", encoding="utf-8")                   # the code itself, once: said
    assert revalidation.changed_since_start() == ["packages/model_measurement/model_measurement/plugin_measuring.py"]
    disk.go.set()


def test_a_spreadsheet_or_document_open_beside_the_files_never_says_restart(monkeypatch, tmp_path, worker):
    """The rules spreadsheet (regulations/.../ithaca_city_rules.xlsx) is opened to read the rules: Excel's owner file
    "~$name" beside it, an editor's backup "name~" or autosave "#name#", never count."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    for name in ("~$ithaca_city_rules.xlsx", "~$notes.DOCX", "can_tighten.yaml~", "#can_tighten.yaml#"):
        (law.parent / name).write_bytes(b"owner")
    assert revalidation.changed_since_start() == []
    (law.parent / "~$x.yaml").write_text("- id: r1\n", encoding="utf-8")       # read by the rule compile (#656)
    assert revalidation.changed_since_start() == ["regulations/jurisdictions/new_york/new_york_state/records/~$x.yaml"]
    disk.go.set()


def test_a_file_written_after_the_worker_began_but_before_its_snapshot_says_restart(monkeypatch, tmp_path, worker):
    """The worker reads some files as it imports, before start() looks: one written after the process began
    (`since_ns`, design_checker/__main__.py STARTED_NS) may differ from its reading, so it is said changed, and
    nothing is published."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    with revalidation._lock:
        revalidation._state.update(files=None, changed=None)
    since = os.stat(law).st_mtime_ns - 1                       # the records file written after the process began
    revalidation.start(since)
    assert revalidation.wait(0) and disk.calls == []
    got = revalidation.status(disk.folder, disk.book, [])
    assert got["state"] == revalidation.CHANGED and any("can_tighten" in w for w in got["why"])
    disk.go.set()


def test_a_copy_that_kept_a_files_old_time_and_size_is_caught_before_any_publish(monkeypatch, tmp_path, house, worker):
    """cp -p or an unzip can put other bytes of the same size under the old time, which the quick look passes; the
    publish reads every file again first, so it never certifies files the worker doesn't hold: restart instead."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    old = os.stat(law)
    law.write_bytes(law.read_bytes().replace(b"not_stricter", b"is_stricter_"))     # other bytes, the same size
    assert os.stat(law).st_size == old.st_size
    os.utime(law, ns=(old.st_atime_ns, old.st_mtime_ns))
    assert revalidation.changed_since_start() == []            # the quick look can't tell
    disk.go.set()
    check_site(_site(), dict(FACTS), interior=house)           # stale: a publish would start
    assert revalidation.wait(30) and disk.calls == []          # but the full read first says changed: none
    found = egress.laws(ITHACA)["laws"]
    assert all(x["rules"] == [] and x["revalidation"]["state"] == revalidation.CHANGED for x in found)
    with pytest.raises(revalidation.FilesChanged, match=r"^Gordium's files changed after it started.*can_tighten"):
        check_site(_site(), dict(FACTS), interior=house)


def test_files_that_cant_be_read_say_so_not_that_they_changed(monkeypatch, tmp_path, worker):
    disk = _Disk(monkeypatch, tmp_path)
    with revalidation._lock:
        revalidation._state["files"] = {"packages/x.py": (0, 0, "0")}

    def unreadable(kept=None):
        raise PermissionError("locked by the checkout")
    monkeypatch.setattr(revalidation, "_files_now", unreadable)
    law = next(x for x in egress.laws(ITHACA)["laws"] if x["key"] == RESIDENTIAL)
    mine = egress._law_items({**law, "short": "Egress"}, None, {}, {}, [], {})
    assert mine[0]["reason"].startswith("Gordium couldn't read its own files after it started: close and reopen "
                                        "Revit (or Rhino) to check with them. ")
    disk.stale = False                  # a current certificate: its one problem is the files' state
    law = next(x for x in egress.laws(ITHACA)["laws"] if x["key"] == RESIDENTIAL)
    assert law["rules"] == [] and law["problems"] == [
        "Gordium couldn't read its own files since this worker started: Gordium's files couldn't be read "
        "(PermissionError: locked by the checkout)"]
    disk.go.set()


def test_a_file_touched_but_unchanged_is_not_a_change(monkeypatch, tmp_path, worker):
    """A time that moved with the same bytes (a checkout rewriting a file as it was) is read and found the same."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    import os
    os.utime(code, ns=(1, 10**18))
    assert revalidation.changed_since_start() == []
    disk.go.set()


def test_gordiums_files_that_cant_be_read_count_as_changed_and_start_never_raises(monkeypatch, tmp_path, worker):
    """Never a current law used with its files unchecked: a look that fails says they changed; and a worker whose
    first look fails still starts (every law then says to restart), publishing nothing."""
    disk = _Disk(monkeypatch, tmp_path)
    with revalidation._lock:
        revalidation._state["files"] = {"packages/x.py": (0, 0, "0")}

    def unreadable(kept=None):
        raise PermissionError("locked by the checkout")
    monkeypatch.setattr(revalidation, "_files_now", unreadable)
    got = revalidation.status(disk.folder, disk.book, [])
    assert got["state"] == revalidation.CHANGED and "couldn't be read" in got["why"][0]
    with revalidation._lock:
        revalidation._state.update(files=None, changed=None)
    revalidation.start()
    assert revalidation.wait(0) and disk.calls == []
    assert revalidation.status(disk.folder, disk.book, [])["state"] == revalidation.CHANGED
    disk.go.set()


def test_a_publish_that_failed_of_itself_is_tried_again_later(monkeypatch, tmp_path, worker):
    """Not the law's rules (a write refused, a compile that crashed): said with why, then tried again after RETRY_S,
    never left failed for the whole session."""
    disk = _Disk(monkeypatch, tmp_path)
    monkeypatch.setattr(published, "ensure",
                        lambda missing_only=False: disk.calls.append(1) or [f"{published._shown(disk.folder)}: disk full"])
    assert revalidation.status(disk.folder, disk.book, ["stale"])["state"] == revalidation.RUNNING
    assert revalidation.wait(30)
    problems = published.frozen(disk.folder, disk.book)["problems"]
    assert revalidation.status(disk.folder, disk.book, problems) == {"state": revalidation.FAILED,
                                                                      "why": [f"{published._shown(disk.folder)}: disk full"]}
    monkeypatch.setattr(revalidation, "_now", lambda: 1e12)        # RETRY_S later
    assert revalidation.status(disk.folder, disk.book, problems)["state"] == revalidation.RUNNING
    assert revalidation.wait(30) and disk.calls == [1, 1]
    disk.go.set()


def test_two_checks_racing_start_one_publish(monkeypatch, tmp_path, worker):
    disk = _Disk(monkeypatch, tmp_path)
    got, ready = [], threading.Barrier(4)

    def look():
        ready.wait(10)
        got.append(revalidation.status(disk.folder, disk.book, ["stale"]))
    threads = [threading.Thread(target=look) for _ in range(4)]
    for t in threads:
        t.start()
    for t in threads:
        t.join(10)
    assert got == [{"state": revalidation.RUNNING}] * 4
    disk.go.set()
    assert revalidation.wait(30) and disk.calls == [1]


def test_only_a_process_that_turns_it_on_re_validates(monkeypatch, tmp_path):
    """A recorder, goldens, replay or a test run: a stale certificate is refused as before, never published behind its
    back (the dropped-law list then stops the recorder: design_checker/recorders.py)."""
    disk = _Disk(monkeypatch, tmp_path)
    assert revalidation.status(disk.folder, disk.book, ["stale"]) is None
    law = next(x for x in egress.laws(ITHACA)["laws"] if x["key"] == RESIDENTIAL)
    assert law["unpublished"] and law["revalidation"] is None and disk.calls == []
    disk.go.set()


def test_a_zoning_certificate_out_of_date_refuses_the_check_saying_it_is_being_re_validated(monkeypatch, tmp_path,
                                                                                            house, worker):
    """A zoning rulebook's certificate refuses the whole check (never a pass); while the worker publishes it again, the
    refusal says so in plain words, and the next check once it is done is answered."""
    zoning = REPO / ITHACA
    real, state, go = published.certificate_path, {"stale": True}, threading.Event()
    monkeypatch.setattr(published, "certificate_path",
                        lambda f, b: tmp_path / "gone.json" if state["stale"] and f == zoning else real(f, b))

    def ensure(missing_only=False):
        assert go.wait(30)
        state["stale"] = False
        return []
    monkeypatch.setattr(published, "ensure", ensure)
    with pytest.raises(ValueError, match=r"^Rules being re-validated: the zoning rules .* Run the check again in a few minutes") as e:
        check_site(_site(), dict(FACTS), interior=house)
    assert "run python -m rule_format publish" not in str(e.value)        # the worker is already publishing
    go.set()
    assert revalidation.wait(30)
    assert _mine(check_site(_site(), dict(FACTS), interior=house))



_AUDIT = r"""
import json, os, sys
opened = set()
def note(event, args):
    if event == "open" and isinstance(args[0], (str, os.PathLike)):
        opened.add(os.path.abspath(os.fsdecode(args[0])))
sys.addaudithook(note)                  # before any of Gordium is imported: its import-time reads are seen too
from design_checker.__main__ import answer
import yaml
from design_checker.check import check_site
sys.path.insert(0, "packages/model_measurement/tests")
from test_measure import FACTS, box, lot
with open(sys.argv[1], encoding="utf-8") as f:            # a one-family house: the Residential Code interior path
    interior = yaml.safe_load(f)
check_site({"units": "ft", "lot": lot([(0, 0), (60, 0), (60, 110), (0, 110)]),
            "buildings": [box(10, 25, 40, 75, 0, 30)], "problems": []}, dict(FACTS), interior=interior)
for path in sys.argv[2:]:
    with open(path, encoding="utf-8") as f:
        assert answer(json.load(f))["ok"], path
assert answer({"id": 2, "cmd": "options", "jurisdiction": "regulations/jurisdictions/new_york/ithaca_city",
               "codes": True, "check_sets": True})["ok"]
print(json.dumps(sorted(opened)))
"""


def test_every_file_a_check_reads_is_one_the_worker_watches(tmp_path):
    """The restart rule is only as safe as what it watches: a file a check reads that isn't watched could change under
    a running worker unseen (the false pass of review round 3). In a fresh Python (so its imports' reads, and every
    lru_cache's first read, are seen), the twelve-unit apartment's Revit request (zoning, the Building Code, the
    Existing Building Code; it reads every file the four-unit's does, and more) and the Setup form's options with its codes and topics: every repo file opened is watched, but the requests
    themselves, compiled code, the certificates (checked against their files every time) and the parse cache (kept by
    the sha256 of the text it read)."""
    import subprocess
    requests = [REPO / f"test_data/test_sites/new_york/ithaca_city/{b}/revit_check_site_request.json"
                for b in ("twelve_unit_apartment",)]      # reads every file the four-unit's does, and more
    env = dict(os.environ, PYTHONPATH=os.pathsep.join(str(p) for p in sorted((REPO / "packages").glob("*"))
                                                      if (p / p.name).is_dir()))
    done = subprocess.run([sys.executable, "-c", _AUDIT, str(HOUSE), *map(str, requests)], capture_output=True, cwd=str(REPO),
                          env=env, timeout=1200)
    assert done.returncode == 0, done.stderr.decode("utf-8", "replace")[-3000:]
    opened = json.loads(done.stdout.decode("utf-8").strip().splitlines()[-1])
    root = REPO.resolve()
    watched = {(REPO / p).resolve() for p in revalidation._files_now()}
    asked = {HOUSE.resolve(), *(p.resolve() for p in requests)}
    unseen = []
    for name in opened:
        f = Path(name).resolve()
        if not f.is_file() or not f.is_relative_to(root) or f in watched or f in asked:
            continue
        rel = f.relative_to(root)
        if ("__pycache__" in rel.parts or published.PUBLISHED in rel.parts or rel.parts[:2] == (".cache", "parsed_yaml")
                or rel.as_posix() == "packages/model_measurement/tests/test_measure.py"):     # the audit's own house
            continue
        unseen.append(rel.as_posix())
    assert unseen == [] and len(watched) > 300, unseen


def test_a_file_rewritten_while_a_publish_runs_is_said_changed_not_certified(monkeypatch, tmp_path, house, worker):
    """A publish takes minutes: a file given other bytes under its old time and size meanwhile (the quick look passes
    it) is caught by the full read after the publish, so the new certificate is never used: restart."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    old = os.stat(law)

    def ensure_and_rewrite(missing_only=False):
        law.write_bytes(law.read_bytes().replace(b"not_stricter", b"is_stricter_"))
        os.utime(law, ns=(old.st_atime_ns, old.st_mtime_ns))
        return disk.ensure(missing_only)
    monkeypatch.setattr(published, "ensure", ensure_and_rewrite)
    disk.go.set()
    check_site(_site(), dict(FACTS), interior=house)
    assert revalidation.wait(30) and len(disk.calls) == 1        # it published, then found the file rewritten
    got = revalidation.status(disk.folder, disk.book, [])
    assert got["state"] == revalidation.CHANGED and any("can_tighten" in w for w in got["why"])


def test_a_certificate_just_published_is_not_used_until_the_files_are_read_again(monkeypatch, tmp_path, house, worker):
    """ensure() puts each new certificate in place as it finishes, rewrites every book of a folder it publishes and
    looks again under the lock: a check in between (the certificate current, the quick look passing a same-time
    rewrite) must use none of them before the full read after the publish. Here a check runs inside the publish, once
    the Residential Code's new certificate is in place: being re-validated, none of its rules used. The zoning
    district's, never stale here and in a folder of its own, is written by no publish of this run, so it is used
    (GOD-212: a law of another folder is never held back by one re-validating)."""
    zoning = [(f, b) for f, b in published.published_folders() if f == (REPO / ITHACA)]
    disk = _Disk(monkeypatch, tmp_path)
    assert zoning
    monkeypatch.setattr(published, "published_folders", lambda repo=REPO: [(disk.folder, disk.book), *zoning])
    seen = {}

    def ensure_then_check(missing_only=False):
        notes = disk.ensure(missing_only)          # the certificate is current from here
        law = next(x for x in egress.laws(ITHACA)["laws"] if x["key"] == RESIDENTIAL)
        seen.update(rules=law["rules"], state=law["revalidation"], items=egress._law_items(
            {**law, "short": "Egress"}, None, {}, {}, [], {}))
        seen["zoning"] = [revalidation.status(f, b, []) for f, b in zoning]
        seen["report"] = check_site(_site(), dict(FACTS), interior=house)["view"]["items"]    # zoning not refused
        return notes
    monkeypatch.setattr(published, "ensure", ensure_then_check)
    disk.go.set()
    check_site(_site(), dict(FACTS), interior=house)
    assert revalidation.wait(30)
    assert seen["rules"] == [] and seen["state"] == {"state": revalidation.RUNNING, "why": [revalidation.JUST_PUBLISHED]}
    assert [i["name"] for i in seen["items"]] == ["Egress rules: being re-validated"]
    assert "missing or out of date" not in seen["items"][0]["reason"] and "new frozen copy" not in seen["items"][0]["reason"]
    assert seen["zoning"] == [None] * len(zoning)                             # current, of another folder: used
    assert seen["report"]
    assert revalidation.status(disk.folder, disk.book, []) is None             # after: used
    assert len(_mine(check_site(_site(), dict(FACTS), interior=house))) > 1


def test_a_start_with_nothing_stale_holds_no_law_back(monkeypatch, tmp_path, house, worker):
    """Every worker re-validates once as it starts: with every certificate current, nothing is published and a check
    meanwhile (here inside the full read of the files) uses every law's rules."""
    disk = _Disk(monkeypatch, tmp_path)
    disk.stale = False
    real, seen = revalidation._rewritten, {}

    def rewritten_with_a_check():
        seen["items"] = _mine(check_site(_site(), dict(FACTS), interior=house))
        return real()
    monkeypatch.setattr(revalidation, "_rewritten", rewritten_with_a_check)
    revalidation._run()
    assert disk.calls == [] and revalidation._state["pending"] == set() and len(seen["items"]) > 1
    assert revalidation.status(disk.folder, disk.book, []) is None
    disk.go.set()


def test_a_re_validation_that_stops_between_its_publish_and_the_read_after_says_restart(monkeypatch, tmp_path, worker):
    """Its certificates may be in place unchecked: never used, every law says restart, saying it didn't finish."""
    disk = _Disk(monkeypatch, tmp_path)

    class Broken(str):
        def __format__(self, spec):
            raise OSError("stderr went away")
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: (setattr(disk, "stale", False), [Broken("x")])[1])
    revalidation._run()
    got = revalidation.status(disk.folder, disk.book, [])
    assert got["state"] == revalidation.CHANGED and revalidation.restart_words(got["why"]) == revalidation.STOPPED_WORDS
    law = next(x for x in egress.laws(ITHACA)["laws"] if x["key"] == RESIDENTIAL)
    assert law["rules"] == [] and law["problems"] == [f"Since this worker started: {revalidation.STOPPED}"]
    disk.go.set()


def test_files_that_cant_be_read_before_a_publish_say_so_and_never_start_one_again(monkeypatch, tmp_path, worker):
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    real = revalidation._files_now

    def files_now(kept=None):
        if kept is None:                 # the full read before a publish
            raise PermissionError("locked by a scan")
        return real(kept)
    monkeypatch.setattr(revalidation, "_files_now", files_now)
    assert revalidation.status(disk.folder, disk.book, ["stale"])["state"] == revalidation.RUNNING
    assert revalidation.wait(30) and disk.calls == []
    got = revalidation.status(disk.folder, disk.book, ["stale"])
    assert got["state"] == revalidation.CHANGED and revalidation.restart_words(got["why"]) == revalidation.UNREADABLE_WORDS
    assert revalidation.wait(0)
    disk.go.set()


def test_a_file_whose_time_is_ahead_of_the_clock_is_not_said_written_since_the_start(monkeypatch, tmp_path, worker):
    """A zip's or a fast clock's time ahead of now: not a write after the process began (else reopening Revit would
    never help)."""
    import time
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    os.utime(law, ns=(time.time_ns() + 10**13, time.time_ns() + 10**13))       # hours ahead
    with revalidation._lock:
        revalidation._state.update(files=None, changed=None)
    time.sleep(0.05)
    revalidation.start(time.time_ns())                          # the process began after the others were written
    assert revalidation.changed_since_start() == []
    disk.go.set()
    assert revalidation.wait(30)


def test_a_law_out_of_date_to_a_check_but_current_to_the_re_validation_is_failed_not_running_forever(
        monkeypatch, tmp_path, worker):
    """A rulebook named another way (its case on Windows, a ".."): frozen() says stale, the run finds it current. Said
    why and tried again later, never "being re-validated" at every check with a full read of the files each time."""
    disk = _Disk(monkeypatch, tmp_path)
    disk.stale = False                                          # current to the run
    seen = ["the rulebook changed: r-1a.yaml"]                  # out of date to the check
    assert revalidation.status(disk.folder, disk.book, seen)["state"] == revalidation.RUNNING
    assert revalidation.wait(30) and disk.calls == []
    assert revalidation.status(disk.folder, disk.book, seen) == {"state": revalidation.FAILED, "why": seen}
    assert revalidation.wait(0)                                 # and no run started for it
    disk.go.set()


def test_the_worker_looks_at_its_files_before_it_imports_any_of_gordium():
    """__main__ takes the snapshot (FIRST_LOOK, rule_format/watched.py loaded by its path) before its first import of
    Gordium's, which reads some files: what those imports read is what it looked at, or a change the next look finds
    (a save or a time-keeping copy landing while it loads; skeptic round of #653). watched.py imports nothing of
    Gordium's."""
    import ast
    main = ast.parse((REPO / "packages/design_checker/design_checker/__main__.py").read_text(encoding="utf-8"))
    ours = {"rule_format", "design_checker", "model_measurement", "project_report", "site_lookup", "envelope_builder"}
    order = []
    for node in main.body:
        if isinstance(node, ast.Assign) and any(getattr(t, "id", "") == "FIRST_LOOK" for t in node.targets):
            order.append("look")
        elif isinstance(node, (ast.Import, ast.ImportFrom)):
            names = [node.module or ""] if isinstance(node, ast.ImportFrom) else [a.name for a in node.names]
            if any(n.split(".")[0] in ours for n in names):
                order.append("import")
    assert order and order[0] == "look", order
    tree = ast.parse((REPO / "packages/rule_format/rule_format/watched.py").read_text(encoding="utf-8"))
    imported = {a.name.split(".")[0] for n in ast.walk(tree) if isinstance(n, ast.Import) for a in n.names}
    imported |= {(n.module or ".").split(".")[0] for n in ast.walk(tree) if isinstance(n, ast.ImportFrom)}
    assert imported <= {"hashlib", "os", "pathlib"}, imported


def test_a_file_changed_while_the_worker_loads_says_restart(monkeypatch, tmp_path, worker):
    """The snapshot taken before the imports (start(first=...)); a file then replaced while it loads, even by a copy
    that kept an old time: its next look says changed, nothing published."""
    disk = _Disk(monkeypatch, tmp_path)
    root, code, law = _watching(monkeypatch, tmp_path)
    first = revalidation._files_now()
    with revalidation._lock:
        revalidation._state.update(files=None, changed=None)
    law.write_text("- id: r310\n  verdict: is_stricter\n", encoding="utf-8")
    os.utime(law, ns=(10 ** 18, 10 ** 18))                      # an old time, kept by the copy
    revalidation.start(None, first)
    assert revalidation.changed_since_start() == [
        "regulations/jurisdictions/new_york/new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml"]
    assert revalidation.wait(30) and disk.calls == []
    disk.go.set()


def test_a_first_look_that_couldnt_read_the_files_says_so(monkeypatch, tmp_path, worker):
    disk = _Disk(monkeypatch, tmp_path)
    with revalidation._lock:
        revalidation._state.update(files=None, changed=None)
    revalidation.start(None, PermissionError("locked"))
    got = revalidation.status(disk.folder, disk.book, [])
    assert got["state"] == revalidation.CHANGED and revalidation.restart_words(got["why"]) == revalidation.UNREADABLE_WORDS
    disk.go.set()


def test_a_current_certificate_of_files_other_than_the_worker_started_with_says_restart(monkeypatch, tmp_path, worker):
    """Whoever published it and whenever (another process within the 2 s between looks, a file changed and changed
    back during this worker's own publish, a copy that kept a file's time and size): a certificate is used only if every
    file it is of has the bytes this worker started with (frozen()'s `hashes` against the start's), else every law says
    to restart (skeptic round of #653)."""
    disk = _Disk(monkeypatch, tmp_path)
    disk.stale = False
    got = published.frozen(disk.folder, disk.book)
    assert got["problems"] == [] and got["hashes"]
    files = revalidation._files_now()
    with revalidation._lock:
        revalidation._state["files"] = files
    assert revalidation.status(disk.folder, disk.book, [], got["hashes"]) is None          # its files: used
    name = next(n for n in got["hashes"] if n.endswith(".yaml"))
    other = {**got["hashes"], name: "0" * 64}                    # a certificate of another version of one file
    # an Excel owner file a certificate counts (its place folder's, until GOD-191) is no file the worker holds: never
    # a restart for it (round 5 of #653: opening the rules spreadsheet would say restart)
    owner = {**got["hashes"], "regulations/jurisdictions/new_york/ithaca_city/~$ithaca_city_rules.xlsx": "1" * 64}
    assert revalidation.status(disk.folder, disk.book, [], owner) is None
    found = revalidation.status(disk.folder, disk.book, [], other)
    assert found == {"state": revalidation.CHANGED, "why": [name]}
    law = next(x for x in egress.laws(ITHACA)["laws"] if x["key"] == RESIDENTIAL)
    assert law["rules"] == []                                    # and it stands for every law
    disk.go.set()


def test_a_check_asked_during_a_run_is_not_failed_by_the_next_one(monkeypatch, tmp_path, worker):
    """A law a check finds stale while a run publishes it is told RUNNING, not remembered: the next run (of another
    law) never fails it with the old mid-publish problems (skeptic round of #653)."""
    disk = _Disk(monkeypatch, tmp_path)
    assert revalidation.status(disk.folder, disk.book, ["stale"])["state"] == revalidation.RUNNING   # run 1 starts
    assert revalidation.status(disk.folder, disk.book, ["stale, mid-publish"])["state"] == revalidation.RUNNING
    disk.go.set()
    assert revalidation.wait(30)
    assert revalidation._state["asked"] == {}
    revalidation._run()                                          # a later run: L current, nothing asked
    assert revalidation._key(disk.folder, disk.book) not in revalidation._state["failed"]


def test_a_same_size_edit_within_the_clock_tick_of_a_look_is_still_found(monkeypatch, tmp_path, worker):
    """A file touched with its bytes the same, looked at, then edited to the same size within one clock tick (its time
    and size those of the look): found at the next look, as each look reads against the start's times, never an earlier
    look's (round 6 of #653: a look that kept its own times missed it for good)."""
    root, code, law = _watching(monkeypatch, tmp_path)
    tick = 10 ** 18
    os.utime(law, ns=(tick, tick))
    assert revalidation.changed_since_start() == []
    size = law.stat().st_size
    law.write_bytes(law.read_bytes().replace(b"not_stricter", b"is_stricter_"))     # other bytes, the same size
    os.utime(law, ns=(tick, tick))
    assert law.stat().st_size == size
    assert revalidation.changed_since_start() == [
        "regulations/jurisdictions/new_york/new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml"]


def test_the_revit_failure_card_knows_the_checkers_restart_and_re_validating_words():
    """The Revit add-in tells the zoning refusals apart by how they start (CheckFailures.cs RestartWords,
    RevalidatingWords): each of the worker's restart words starts with one of them, and zoning's re-validating refusal
    with the other, so the card says what to do (round 5 of #653)."""
    import re
    cs = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/CheckFailures.cs").read_text(encoding="utf-8")
    block = cs[cs.index("RestartWords ="):cs.index("];", cs.index("RestartWords ="))]
    starts = re.findall(r'"([^"]+)"', block)
    assert len(starts) == 3
    for words in (revalidation.RESTART_WORDS, revalidation.UNREADABLE_WORDS, revalidation.STOPPED_WORDS):
        assert sum(words.startswith(s) for s in starts) == 1, words
    revalidating = re.search(r'RevalidatingWords = "([^"]+)"', cs)[1]
    report = (REPO / "packages/project_report/project_report/report.py").read_text(encoding="utf-8")
    assert f'raise ValueError(f"{revalidating}: the zoning rules' in report


def test_the_names_every_walk_leaves_out_are_one_rule_in_watched_and_rulebook():
    """rulebook re-exports watched.py's GENERATED_NAMES, GENERATED_SUFFIXES, PUBLISHED_SUFFIX and generated_name, and
    #656's OFFICE_SUFFIXES and open_beside, the very objects: an edit of one can't leave the other behind."""
    from rule_format import rulebook, watched
    for name in ("GENERATED_NAMES", "GENERATED_SUFFIXES", "PUBLISHED_SUFFIX", "generated_name", "OFFICE_SUFFIXES",
                 "open_beside"):
        assert getattr(rulebook, name) is getattr(watched, name), name
    assert revalidation.open_beside is watched.open_beside
    assert published._left_out is watched.generated_name
    text = (REPO / "packages/rule_format/rule_format/rulebook.py").read_text(encoding="utf-8")
    assert "def generated_name" not in text and "GENERATED_NAMES = " not in text      # one copy only
    assert "def open_beside" not in text and "OFFICE_SUFFIXES = " not in text
    assert "def _open_beside" not in (REPO / "packages/rule_format/rule_format/watched.py").read_text(encoding="utf-8")


def test_an_excel_owner_file_and_what_the_watch_always_left_out_of_the_code_are_both_left_out(tmp_path):
    """#653 with #656: one rule, watched.generated_name (open_beside within it), leaves out Excel's "~$a.xlsx" (and a
    backup, an autosave) in rulebook's walks and the worker's watch alike, and the watch of the code (packages/) still
    leaves out what it always did (compiled code, caches, the tests, hidden files); a "~$" name the compile reads by
    its suffix is still watched, and so is a folder named "old~" (open_beside is of file names)."""
    from rule_format import rulebook, watched
    for name in ("~$a.xlsx", "~$ithaca_city_rules.xlsx", "notes.yaml~", "#notes.yaml#"):
        assert watched.generated_name(name) and rulebook.generated_name(name), name
    for name in ("~$x.yaml", "a.yaml", "a.xlsx"):
        assert not watched.generated_name(name) and not rulebook.generated_name(name), name
    code = tmp_path / "packages" / "pkg"
    for folder in ("tests", "__pycache__", "x.egg-info", ".pytest_cache"):
        (code / folder).mkdir(parents=True)
        (code / folder / "a.yaml").write_text("x\n", encoding="utf-8")
    kept = ("a.py", "a.yaml", "~$x.yaml", "old~/a.yaml", "#old#/a.yaml")
    for folder in ("old~", "#old#"):
        (code / folder).mkdir()
    for name in kept + ("~$a.xlsx", "notes.yaml~", "#notes.yaml#", "m.pyc", "m.pyo", "w.tmp", ".lock"):
        (code / name).write_text("x\n", encoding="utf-8")
    got = sorted(f.relative_to(tmp_path).as_posix() for f in watched.watched_files(tmp_path))
    assert got == sorted(f"packages/pkg/{n}" for n in kept)


def test_the_watch_holds_every_file_of_the_law_a_certificate_counts_and_no_rule_of_its_own(tmp_path):
    """The law's files the worker watches are those a certificate counts (published._folder_inputs: place_files and
    shared_files), by one rule in watched.py (UNCERTIFIED_FOLDERS, uncertified_name), and a place's source PDFs and
    forms besides (which no certificate counts: held, they only say restart when one changes): a rule file in
    a "build/" (or "tests/", "__pycache__/", ".x/", "old~/") is certified and watched both, never certified unwatched,
    which says restart for every law, every time (review of the #656 merge); the certificates' folder, a hidden file
    and an Excel owner file are neither."""
    from rule_format import watched
    place = tmp_path / "regulations" / "jurisdictions" / "somewhere" / "place"
    research = tmp_path / "docs" / "research"
    files = [place / n for n in ("rules.yaml", "~$x.yaml", "build/x.yaml", "tests/x.yaml", "__pycache__/x.yaml",
                                 ".hidden/x.yaml", "x.egg-info/x.yaml", "old~/x.yaml", "bin/m.pyc", "w.tmp",
                                 "stray.published.json", "~$a.xlsx", "notes.yaml~", ".lock", ".x.yaml", "._r.yaml", ".DS_Store",
                                 "7_published_rulebooks/R-1b.published.json")]
    files += [research / n for n in ("report.md", "build/r.md", "~$r.docx")]
    shared = tmp_path / "regulations" / "topics"         # the shared law, outside any place (published.shared_files)
    files += [shared / n for n in ("topics.yaml", "build/t.yaml", "7_published_rulebooks/s.yaml")]   # rounds 3, 4
    for f in files:
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text("x\n", encoding="utf-8")
    beside = [place / "1_source_documents" / "code.pdf", place / "forms" / "permit.xlsx"]   # held, not certified
    for f in beside + [place / "1_source_documents" / "sources.yaml", place / "forms" / "forms.yaml"]:
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text("x\n", encoding="utf-8")
    certified = published._folder_inputs(place, tmp_path)
    held = {f.relative_to(tmp_path).as_posix() for f in watched.watched_files(tmp_path)}
    beside = {f.relative_to(tmp_path).as_posix() for f in beside}
    assert held == certified | beside and not beside & certified
    assert "regulations/jurisdictions/somewhere/place/build/x.yaml" in held
    assert "docs/research/build/r.md" in held and "regulations/topics/build/t.yaml" in held
    # a hidden name the compile reads by its suffix counts, certified and watched both; .DS_Store neither (GOD-191)
    assert "regulations/jurisdictions/somewhere/place/.x.yaml" in held
    assert "regulations/jurisdictions/somewhere/place/._r.yaml" in held
    assert "regulations/jurisdictions/somewhere/place/.DS_Store" not in held
    # a shared file is certified in any folder (shared_files), so watched in any: a "7_published_rulebooks" is a law
    # folder's certificates only (round 4: leaving it out of the shared hid a report a rule cites from the certificate)
    assert "regulations/topics/7_published_rulebooks/s.yaml" in held
    assert "regulations/jurisdictions/somewhere/place/7_published_rulebooks/R-1b.published.json" not in held
    assert not any(n.endswith(("~$a.xlsx", "notes.yaml~", ".lock", "R-1b.published.json", "~$r.docx")) for n in held)
    assert published.PUBLISHED in watched.UNCERTIFIED_FOLDERS


def test_the_pane_line_of_each_restart_reads_without_brackets_or_a_second_colon():
    """Each restart's words (changed, unreadable, stopped) as the pane's line under the verdict: a semicolon, no brackets
    of their own inside the pane's (round 8 of #653)."""
    assert [egress._down_of(w) for w in (revalidation.RESTART_WORDS, revalidation.UNREADABLE_WORDS,
                                          revalidation.STOPPED_WORDS)] == [
        "Gordium's files changed after it started; close and reopen Revit or Rhino to check with them",
        "Gordium couldn't read its own files after it started; close and reopen Revit or Rhino to check with them",
        "Gordium's check of its files after publishing rules didn't finish; close and reopen Revit or Rhino to check "
        "with them"]


def test_the_revit_tests_and_renders_feed_the_pane_the_words_egress_says():
    """The C# tests and pane renders of the line under the verdict use egress's own `down` words, typed there by hand:
    a later change of them here fails this, not only a look at a render (round 9 of #653)."""
    words = [egress.REVALIDATING_DOWN, egress._down_of(revalidation.RESTART_WORDS)]
    for path in ("apps/revit_addin/tests/Gordium.Revit.Reading.Tests/CodeBookRowsTests.cs",
                 "apps/revit_addin/tools/pane_renders/Program.cs"):
        text = (REPO / path).read_text(encoding="utf-8")
        assert all(f'"{w}"' in text for w in words), path


def test_the_fake_worker_the_revit_tests_run_says_the_workers_own_restart_words():
    """The C# tests' fake worker (Gordium.Worker.Tests/fake_worker.py) refuses with revalidation.RESTART_WORDS typed by
    hand: a later change of them fails this, so those tests never quietly check other words (GOD-189 round 5)."""
    import re
    text = (REPO / "apps/revit_addin/tests/Gordium.Worker.Tests/fake_worker.py").read_text(encoding="utf-8")
    assert re.search(r'^CHANGED_WORDS = "([^"]+)"', text, re.M)[1] == revalidation.RESTART_WORDS


def test_a_law_being_re_validated_keeps_its_books_own_title_never_its_file_name(monkeypatch, tmp_path, house, worker):
    """GOD-213 (#657's live check: "– Hidden  gov.ny.building.2025.pdf: not checked"): a law whose rules didn't run has
    no documents from its certificate; its book is still listed by its sources.yaml title, never its file name."""
    disk = _Disk(monkeypatch, tmp_path)
    titles = {d["file"]: d["title"] for d in yaml.safe_load(
        (disk.folder / "1_source_documents/sources.yaml").read_text(encoding="utf-8"))["documents"]}
    during = check_site(_site(), dict(FACTS), interior=house)
    assert [i["name"] for i in _mine(during)] == ["Egress rules: being re-validated"]
    mine = [d for d in during["view"]["contents"] if d["key"] == RESIDENTIAL]
    assert mine and all(d["document"] == titles[d["file"]] != d["file"] for d in mine), mine
    disk.go.set()


def test_a_re_validation_holds_back_only_the_books_of_the_folders_it_may_rewrite(monkeypatch, tmp_path, worker):
    """GOD-212 (#657's live check: a comment added to a Maine rule file held New York's egress back for minutes): while
    a run publishes, the laws a check says RUNNING are every book of each folder with a stale one (publish(folder)
    writes them together), never a current law of another folder. Both ways: Maine stale and New York current, New
    York is used (None) and both Maine books held; New York stale too, it is held (RUNNING)."""
    maine, ny = tmp_path / "maine_state", tmp_path / "new_york_state"
    books = [(maine, maine / "a.yaml"), (maine, maine / "b.yaml"), (ny, ny / "general.yaml")]
    monkeypatch.setattr(published, "published_folders", lambda repo=REPO: books)
    for stale_ones in ([books[0]], [books[0], books[2]]):
        seen = {}
        monkeypatch.setattr(published, "frozen", lambda f, b, memo=None, repo=REPO, s=stale_ones:
                            {"problems": ["out of date"] if (f, b) in s else [], "hashes": {}})

        def ensure(missing_only=False):
            seen.update({b.name: revalidation.status(f, b, []) for f, b in books})
            return []
        monkeypatch.setattr(published, "ensure", ensure)
        monkeypatch.setattr(revalidation, "_rewritten", lambda: [])
        revalidation._run()
        held = {"state": revalidation.RUNNING, "why": [revalidation.JUST_PUBLISHED]}
        assert seen["a.yaml"] == seen["b.yaml"] == held, seen          # a stale book and its folder's other one
        assert seen["general.yaml"] == (held if books[2] in stale_ones else None), (stale_ones, seen)
        assert revalidation._state["pending"] == set()                 # all used again after the read
