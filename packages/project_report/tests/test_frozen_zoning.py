"""A check reads each zoning rulebook's checks frozen (rule_format/published.py: compile, then freeze), never running
them again per check: the frozen answer equals a live compile_zoning for every district, a missing or stale
certificate gives no report (so no row of that district passes), and the rows come from the very bytes checked.
"""

import json
from pathlib import Path

import pytest

from rule_format import published
from rule_format.rulebook import REPO, load, read_rulebook, rulebook_for

from project_report import report

ITHACA = REPO / "regulations/jurisdictions/new_york/ithaca_city"
SITE = REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/spreadsheet_design.yaml"


def test_the_frozen_zoning_checks_equal_a_live_compile_for_every_district():
    books = published.books_of(ITHACA)
    assert len(books) >= 20 and all(b.parent.name in ("5_zoning_rules", "drafted") for b in books)
    for book in books:
        live = published.compile_zoning(ITHACA, book)
        got = published.frozen(ITHACA, book)
        assert live["problems"] == [] and {k: got[k] for k in live} == live, book.name
        assert got["book"] == read_rulebook(book) and got["kinds"]["use"], book.name     # its one file


def test_a_missing_or_stale_zoning_certificate_gives_no_report(monkeypatch, tmp_path):
    book = rulebook_for(ITHACA, load(SITE)["zone"])
    real = published.certificate_path
    monkeypatch.setattr(published, "certificate_path",
                        lambda f, b: tmp_path / "gone.json" if Path(b) == book else real(f, b))
    with pytest.raises(ValueError, match="frozen copy can't be used.*no certificate at"):
        report.tables(SITE)
    (tmp_path / "gone.json").write_bytes(real(ITHACA, book).read_bytes().replace(b'"sha256": "', b'"sha256": "0', 1))
    with pytest.raises(ValueError, match="is stale"):
        report.tables(SITE)


def test_the_report_and_the_check_take_the_rules_from_the_bytes_checked_never_a_second_read(monkeypatch):
    """Review the old path: the check read the rulebook again after the report's checks (check.py) and built a second
    Context for its uses. Any later read of the rulebook here gives no rules: the rows and the check's rules are
    still the checked ones."""
    book = rulebook_for(ITHACA, load(SITE)["zone"])
    real = report.load
    monkeypatch.setattr(report, "load", lambda p: {"rules": []} if Path(p) == book else real(p))
    t = report.tables(SITE)
    assert t["rules"] == load(book)["rules"] and t["output"] and t["uses"]


def test_a_checks_verdicts_come_from_the_checked_rulebook_never_a_second_read_in_check(monkeypatch):
    """Review round 1 of PR 4 (F2): check.py read the rulebook again after the report's checks, so a rulebook saved in
    between could decide a verdict from rules no one checked. With check.load giving rules that would fail everything
    for this rulebook, the check's rows are the same as with the real one."""
    import copy
    import sys
    from design_checker import check
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_measure import FACTS, box, lot
    site = {"units": "ft", "lot": lot([(0, 0), (60, 0), (60, 110), (0, 110)]),
            "buildings": [box(10, 25, 40, 75, 0, 30)], "problems": []}
    before = check.check_site(copy.deepcopy(site), dict(FACTS))["view"]["items"]
    book = rulebook_for(ITHACA, FACTS["zone"])
    real = check.load

    def edited(p):
        got = real(p)
        if Path(p) == book:
            got = copy.deepcopy(got)
            for r in got["rules"]:
                if r.get("check"):
                    r["check"] = "front_yard < 0"
        return got
    monkeypatch.setattr(check, "load", edited)
    after = check.check_site(copy.deepcopy(site), dict(FACTS))["view"]["items"]
    assert [(i["id"], i["status"]) for i in after] == [(i["id"], i["status"]) for i in before]


def test_the_worker_publishes_as_it_starts_and_answers_meanwhile(monkeypatch):
    """Review rounds 3 and 4 of PR 4: a missing zoning certificate refuses the whole check, and nothing published for
    a worker started by the Rhino plugin or by hand; then publishing before `hello` took longer (80 s after a shared
    file changed) than the hosts wait for a worker to start, so they killed it. `serve` now publishes beside answering:
    its first answer doesn't wait on the publish, and an error in it never stops the worker."""
    import io
    import os
    import sys
    import threading
    from design_checker import __main__ as worker
    from rule_format import revalidation
    release, served = threading.Event(), []
    monkeypatch.setattr(published, "ensure", lambda missing_only=False: release.wait(30) and [])
    monkeypatch.setattr(worker, "serve", lambda **kw: served.append(release.is_set()))
    monkeypatch.setattr(os, "dup", lambda fd: fd)
    monkeypatch.setattr(os, "fdopen", lambda fd, *a, **k: io.StringIO())
    monkeypatch.setattr(os, "dup2", lambda a, b: None)
    monkeypatch.setattr(sys, "stdout", sys.stdout)
    try:
        assert worker.main(["serve"]) == 0
        assert served == [False]                       # answered while the publish was still running
        release.set()
        assert revalidation.wait(30)
        monkeypatch.setattr(published, "ensure", lambda missing_only=False: 1 / 0)
        revalidation._run()                            # logged, never raised
    finally:
        release.set()
        revalidation.stop()
        revalidation.wait(30)


def test_a_lock_left_by_a_publisher_that_died_is_taken_at_once(monkeypatch, tmp_path):
    """Review round 4 of PR 4: a worker killed mid-publish left the lock, and every later publisher waited ten minutes
    on it. A lock whose owner is gone is taken at once."""
    import subprocess
    import sys
    import time
    dead = subprocess.run([sys.executable, "-c", "import os; print(os.getpid())"], capture_output=True)
    pid = int(dead.stdout.decode("ascii").strip())
    lock = tmp_path / ".publishing.lock"
    lock.write_bytes(str(pid).encode("ascii"))
    monkeypatch.setattr(published, "LOCK", lock)
    start = time.time()
    with published._lock():
        assert lock.read_bytes() == str(__import__("os").getpid()).encode("ascii")
    assert time.time() - start < 5 and not lock.exists()
    assert published._alive(__import__("os").getpid()) and not published._alive(pid)


def test_ensure_on_current_certificates_hashes_each_file_once(monkeypatch):
    """Review round 3 of PR 4 (F2): Ithaca's 21 districts share their inputs, and ensure() hashed them again for each,
    about 25 times slower than before PR 4. Within one ensure, each file is hashed once."""
    published.ensure()
    seen = []
    real = published._sha
    monkeypatch.setattr(published, "_sha", lambda p: seen.append(str(p)) or real(p))
    assert published.ensure() == []
    assert seen and len(seen) == len(set(seen))


def test_a_certificate_records_its_files_as_the_compile_read_them(monkeypatch):
    """Review rounds 5 and 6 of PR 4 (P1, false pass): the fingerprints were taken after the compile, so a file saved
    meanwhile (a rulebook, measures.yaml, rulebook.py; even with its time kept) was frozen as checked though the
    compile had read its older bytes. The fresh process hashes each repo file as it opens it, and each module's source
    as it compiles it; the certificate keeps those, so a file saved meanwhile is a changed input (stale: refused at
    every check), and one read twice with different bytes refuses the publish."""
    import os
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    book = published.books_of(maine)[0]
    key = os.path.normcase(os.path.abspath(str(book)))
    monkeypatch.setattr(published, "compiled", lambda f, b: {"problems": [], "kinds": {}, "documents": {}})
    rulebook_py = REPO / "packages/rule_format/rule_format/rulebook.py"
    code_key = os.path.normcase(os.path.abspath(str(rulebook_py.resolve())))
    out = json.loads(published._child(str(maine), str(REPO), [("open", str(book))], [True],
                                      {key: {"1" * 64}}, {code_key: "2" * 64}))
    (cert,) = out.values()
    assert cert["book"]["sha256"] == "1" * 64 != published._sha(book)
    assert cert["validator"]["packages/rule_format/rule_format/rulebook.py"] == "2" * 64
    with pytest.raises(published.PublishError, match="changed while it was being compiled"):
        published._child(str(maine), str(REPO), [], [True], {key: {"1" * 64, "3" * 64}}, {})
    child = published._CHILD
    assert child.index("sys.addaudithook(_hook)") < child.index("from rule_format")
    assert '"compile"' in child and "hashlib.sha256(f.read())" in child

def test_a_certificate_held_open_for_a_moment_is_still_replaced_and_the_lock_still_freed(monkeypatch, tmp_path):
    """Review round 5 of PR 4: on Windows os.replace and unlink fail while another process reads the file (a check
    reading a certificate, a waiter reading the lock's owner); one such moment aborted the publish or left the lock.
    Both are tried again; a folder that still can't be written never stops the others."""
    import os
    folder = REPO / "regulations/jurisdictions/maine/maine_state"
    book = published.books_of(folder)[0]
    path = tmp_path / "general.published.json"
    monkeypatch.setattr(published, "certificate_path", lambda f, b: path)
    monkeypatch.setattr(published, "fresh", lambda f: {book: published.dumps({"result": {"problems": []},
                                                                             "outside_repo_reads": []})})
    real_replace, real_unlink, fails = os.replace, Path.unlink, {"replace": 1, "unlink": 1}

    def replace(a, b):
        if fails["replace"]:
            fails["replace"] -= 1
            raise PermissionError(5, "in use")
        return real_replace(a, b)

    def unlink(self, missing_ok=False):
        if self.name == ".publishing.lock" and fails["unlink"]:
            fails["unlink"] -= 1
            raise PermissionError(32, "in use")
        return real_unlink(self, missing_ok=missing_ok)
    monkeypatch.setattr(published.os, "replace", replace)
    monkeypatch.setattr(Path, "unlink", unlink)
    assert published.publish(folder) == {book: []} and path.is_file() and not list(tmp_path.glob(".*.tmp"))
    monkeypatch.setattr(published, "LOCK", tmp_path / ".publishing.lock")
    with published._lock():
        pass
    assert not (tmp_path / ".publishing.lock").exists() and fails == {"replace": 0, "unlink": 0}


def test_a_running_publisher_is_alive_whoever_started_it():
    """Review round 5 of PR 4: the lock's owner check was pinned only through this process's own id; a running child
    must read as alive (else a live publisher's lock would be taken), a finished one as gone."""
    import subprocess
    import sys
    child = subprocess.Popen([sys.executable, "-c", "import time; time.sleep(30)"])
    try:
        assert published._alive(child.pid)
    finally:
        child.kill()
        child.wait()
    assert not published._alive(child.pid)


def test_only_its_owner_frees_a_lock_and_a_slow_live_owner_keeps_it(monkeypatch, tmp_path):
    """Review round 6 of PR 4: a lock older than ten minutes was taken even from a publisher still running (a publish
    took 16 minutes on a busy laptop), and its owner then deleted the newcomer's lock: two publishers at once. A live
    owner keeps its lock up to LOCK_STALE_S (an hour; after that it is taken, as process ids are reused), and only
    its owner frees it."""
    import os
    import subprocess
    import sys
    import time
    lock = tmp_path / ".publishing.lock"
    monkeypatch.setattr(published, "LOCK", lock)
    with published._lock():
        lock.write_bytes(b"999999999")                                    # taken over meanwhile by someone else
    assert lock.read_bytes() == b"999999999"                              # not ours: left alone
    lock.unlink()
    child = subprocess.Popen([sys.executable, "-c", "import time; time.sleep(30)"])
    try:
        lock.write_bytes(str(child.pid).encode("ascii"))
        old = time.time() - 20 * 60                                       # 20 minutes: a slow publish
        os.utime(lock, (old, old))
        monkeypatch.setattr(published.time, "sleep", lambda s: (_ for _ in ()).throw(TimeoutError("waits, as it should")))
        try:
            with published._lock():
                raise AssertionError("took a live owner's lock")
        except TimeoutError:
            pass
        assert lock.read_bytes() == str(child.pid).encode("ascii")
    finally:
        child.kill()
        child.wait()


def test_a_certificate_records_each_folder_as_the_compile_first_listed_it(monkeypatch):
    """Review round 6 of PR 4 (confirming sceptic): a file that appeared in the law folder after the compile had asked
    whether it exists (Maine's 4_term_definitions/uses.yaml: a stat, no audit event) got a current certificate, as the
    folders were listed only after the compile. Each folder is recorded as first listed in the compile's process (the
    law folder's and the shared folders before compiling), so such a file leaves the certificate stale."""
    import os
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    terms = maine / "4_term_definitions"
    key = os.path.normcase(os.path.abspath(str(terms)))
    then = sorted(("d " if e.is_dir() else "f ") + e.name for e in os.scandir(terms))
    then = sorted(set(then) ^ {"f uses.yaml"})          # as if uses.yaml came or went after the compile looked
    monkeypatch.setattr(published, "compiled", lambda f, b: {"problems": [], "kinds": {}, "documents": {}})
    out = json.loads(published._child(str(maine), str(REPO), [], [True], {}, {}, {key: then}))
    (cert,) = out.values()
    rel = terms.relative_to(REPO).as_posix()
    assert rel in cert["listed"] and cert["listed"][rel] != published._listing(terms)
