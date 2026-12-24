"""GOD-185 part 3: the worker publishes an out-of-date law certificate again in the background
(rule_format/revalidation.py). Meanwhile the answer says so plainly, the law's rules unused (one needs-review item,
never a pass); the next check once it is done has the law's full rows; a re-validation that fails keeps saying review
with why and isn't started again for the same failure; two checks racing start one publish."""

import sys
import threading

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
        revalidation._state.update(on=True, failed={}, code=None, changed=None, looked=None)
    yield
    revalidation.stop()
    assert revalidation.wait(30)
    with revalidation._lock:
        revalidation._state.update(failed={}, code=None, changed=None, looked=None)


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
    assert "Check again in a few minutes" in mine[0]["reason"] and "no certificate at" in mine[0]["reason"]
    assert "run python -m rule_format publish" not in mine[0]["reason"]         # the worker is already publishing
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
    files = {"general.yaml": "as broken"}                       # the law's files' contents, as _digest reads them
    monkeypatch.setattr(revalidation, "_digest", lambda folder: repr(sorted(files.items())))
    check_site(_site(), dict(FACTS), interior=house)           # finds it stale: the publish starts, then is refused
    disk.go.set()
    assert revalidation.wait(30)
    for _ in range(2):                                         # the same failure: said, never published again
        mine = _mine(check_site(_site(), dict(FACTS), interior=house))
        assert [(i["name"], i["status"]) for i in mine] == [("Egress rules", present.REVIEW)]
        assert "couldn't be validated (" in mine[0]["reason"] and "Review this law yourself" in mine[0]["reason"]
        assert "R310.2.1's formula names a measure that isn't defined" in mine[0]["reason"]
        assert revalidation.wait(0) and disk.calls == [1]
    # the same file edited again (its fix): the stale reasons read the same (they name the file, not its contents),
    # but its contents changed, so it is tried again, and the check after that has the rows
    files["general.yaml"] = "fixed"
    disk.refuse = None
    mine = _mine(check_site(_site(), dict(FACTS), interior=house))
    assert mine[0]["name"] == "Egress rules: being re-validated" and len(disk.calls) == 2
    assert revalidation.wait(30)
    assert len(_mine(check_site(_site(), dict(FACTS), interior=house))) > 1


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


def test_once_gordiums_code_changes_on_disk_nothing_is_published_and_every_law_says_restart(monkeypatch, tmp_path,
                                                                                           house, worker):
    """The worker checks with the code it loaded; a publish validates with the code on disk. Once any of Gordium's
    code changes on disk (a pull while Revit is open), nothing is published (it would be validated by code other than
    what checks it), and every law is dropped, its certificate current or not (published by this worker, by another
    process, or before): one needs-review item saying to restart, never its rows. Zoning refuses the check the same
    way. A module the worker imports only later counts too: every file of packages/ is looked at."""
    disk = _Disk(monkeypatch, tmp_path)
    module = tmp_path / "plugin_measuring.py"                 # one imported only at a check
    module.write_text("old = 1\n", encoding="utf-8")
    monkeypatch.setattr(revalidation, "_code_files", lambda: [module])
    monkeypatch.setattr(revalidation, "LOOKED_S", 0.0)
    with revalidation._lock:
        revalidation._state["code"] = revalidation._code_now()
    disk.go.set()
    first = _mine(check_site(_site(), dict(FACTS), interior=house))   # the code as it started: published
    assert first[0]["name"] == "Egress rules: being re-validated"
    assert revalidation.wait(30) and disk.calls == [1]
    assert len(_mine(check_site(_site(), dict(FACTS), interior=house))) > 1
    module.write_text("new = 22\n", encoding="utf-8")               # the pull
    for stale in (False, True):                                    # its certificate current, then out of date again
        disk.stale = stale
        found = egress.laws(ITHACA)["laws"]
        assert all(law["rules"] == [] and law["revalidation"]["state"] == revalidation.CODE_CHANGED for law in found)
        with pytest.raises(ValueError, match=r"zoning rules .* Gordium's own code changed on disk .*plugin_measuring"):
            check_site(_site(), dict(FACTS), interior=house)
        assert revalidation.wait(0) and disk.calls == [1]          # never published by the changed code
    mine = egress._law_items({**found[0], "short": "Egress"}, None, {}, {}, [], {})
    assert [(i["name"], i["status"]) for i in mine] == [("Egress rules: restart to use them", present.REVIEW)]
    assert "Close and reopen Revit (or Rhino)" in mine[0]["reason"] and "plugin_measuring.py" in mine[0]["reason"]


def test_gordiums_code_that_cant_be_read_counts_as_changed(monkeypatch, tmp_path, worker):
    """Never a current law used with its code unchecked: a look at the code that fails says it changed."""
    disk = _Disk(monkeypatch, tmp_path)
    with revalidation._lock:
        revalidation._state["code"] = {"packages/x.py": (0, 0, "0")}

    def unreadable(kept=None):
        raise PermissionError("locked by the checkout")
    monkeypatch.setattr(revalidation, "_code_now", unreadable)
    got = revalidation.status(disk.folder, disk.book, [])
    assert got["state"] == revalidation.CODE_CHANGED and "couldn't be read" in got["why"][0]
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
    with pytest.raises(ValueError, match=r"^Rules being re-validated: the zoning rules .* Check again in a few minutes") as e:
        check_site(_site(), dict(FACTS), interior=house)
    assert "run python -m rule_format publish" not in str(e.value)        # the worker is already publishing
    go.set()
    assert revalidation.wait(30)
    assert _mine(check_site(_site(), dict(FACTS), interior=house))
