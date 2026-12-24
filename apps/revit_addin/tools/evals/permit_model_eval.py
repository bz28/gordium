"""The real permit models' eval (test_data/permit_models/EVAL.md): four architect's permit-set Revit models, read by the
add-in in Revit 2027 and checked, the result graded against the architect's own code statements (statements.yaml).

    python permit_model_eval.py requests <slug> --trial <dir> --original <.rvt>
        copies the original to <dir> (the original itself is never opened) and writes there: <slug>_upgrade.json (a
        set_marks request: the copy opened, which upgrades it, and saved as <slug>_2027.rvt with no marks set) and
        <slug>_check_<pass>.json, two check_project requests on the upgraded copy, each sent anyway as the Setup form's
        Check now anyway (these models draw no street edge): as_received (only the zone, without which nothing is sent)
        and after_setup (the Setup facts of setup_facts.yaml, set on Project Information)
    python permit_model_eval.py extract <slug> <results.jsonl> <as_received|after_setup> [--offset N]
        from the trial log's first check_project line for <slug>'s model from byte N on (the log is large), writes
        test_data/permit_models/<slug>/revit_request_<pass>.json (what the add-in sent the checker: only Gordium's read
        of the model), revit_read_<pass>.yaml (the read's time and what it left out) and gordium_result_<pass>.yaml (the
        answer's digest, which the replay test pins)
    python permit_model_eval.py inside <slug> <results.jsonl> [--offset N]
        from the first read_interior line for <slug>'s model from byte N on (a read_inside_request.json of the upgraded
        copy), writes test_data/permit_models/<slug>/revit_read_inside.yaml: why the rooms, stairs and guards weren't
        read, and what Revit's layer saw of the stairs and enclosed areas
    python permit_model_eval.py render
        writes each model's grade table into test_data/permit_models/EVAL.md (from grades.yaml and statements.yaml)

replay and extract publish every law certificate first (as goldens does) and write nothing from an answer short of a
law (its `dropped_laws`, Revit's or today's: design_checker/recorders.py); every command stops when the Gordium code
it imported isn't this checkout's (rule_format/own_checkout.py). GOD-185.

The models are a real client's: never in the repository, and the originals are never opened (a copy is). Plain code, no
AI.
"""

from __future__ import annotations

import argparse
import collections
import json
import re
import shutil
import sys
from pathlib import Path

import yaml

REPO = Path(__file__).resolve().parents[4]
FOLDER = REPO / "test_data/permit_models"
MODELS = {"288_linwood_ave": "288 Linwood building permit 05.12.14.rvt",
          "385_rhode_island": "385 Rhode Island - permit 12.19.14.rvt",
          "422_auburn_ave": "422 Auburn permit.rvt",
          "365_connecticut": "Europa Restaurant.rvt"}
PROTOCOL = "1.3"            # the add-in's (Gordium.Worker/Protocol.cs Version), as the twelve-unit recording names it


def setup_marks(slug: str) -> dict:
    """The Setup facts the eval states, by mark name: the stand-ins (zone, use) and the permit set's own facts."""
    s = yaml.safe_load((FOLDER / slug / "setup_facts.yaml").read_text(encoding="utf-8"))
    marks = {name: v["value"] for name, v in (s.get("stand_ins") or {}).items()}
    marks.update({name: v["value"] for name, v in (s.get("facts") or {}).items()})
    return marks


def upgrade_request(slug: str, trial: Path) -> dict:
    return {"model": str(trial / f"{slug}_original.rvt"), "save_as": str(trial / f"{slug}_2027.rvt"),
            "by": "the permit model eval: an upgraded copy, no marks set", "marks": []}


PASSES = ("as_received", "after_setup")


def check_request(slug: str, trial: Path, which: str) -> dict:
    """A check of the upgraded copy (closed unsaved, so neither pass sees the other's marks), sent anyway. As received:
    only the zone, without which nothing is sent (an Ithaca stand-in: Gordium knows no other place's zoning). After
    Setup: every Setup fact setup_facts.yaml states, as the architect answers them from the permit set's notes."""
    marks = setup_marks(slug)
    if which == "as_received":
        marks = {"Gordium: Zone": marks["Gordium: Zone"]}
    elif which != "after_setup":
        raise ValueError(which)
    return {"model": str(trial / f"{slug}_2027.rvt"), "anyway": True, "marks": marks}


def entries(log: Path, offset: int = 0):
    """Each line of the trial log from byte `offset` on: an offset at a line's start (the log's size before a request,
    as the runbook takes it) keeps that line; one inside a line skips the rest of it (review round 1: the first line
    was skipped either way, so a pass could be read from the next pass's line). An offset past the log's end means it
    rolled over since (the add-in keeps it under a cap, the file before it as results.previous.jsonl: GOD-187): the
    previous file is read from the offset, then the whole log."""
    previous = log.with_name(log.stem + ".previous" + log.suffix)
    if offset > log.stat().st_size and previous.is_file():
        yield from _lines(previous, offset)
        offset = 0
    yield from _lines(log, offset)


def _lines(log: Path, offset: int):
    with log.open("rb") as f:
        if offset:
            f.seek(offset - 1)
            if f.read(1) != b"\n":
                f.readline()
        for raw in f:
            if raw.strip():
                yield json.loads(raw.decode("utf-8"))


def _of(entry: dict, slug: str) -> bool:
    return str(entry.get("file") or "").replace("\\", "/").endswith(f"/{slug}_2027.rvt")


def first_line(log: Path, slug: str, what: str, offset: int = 0) -> dict:
    """The first `what` line (check_project, read_interior) for <slug>'s upgraded copy from the offset on: each pass
    is extracted from its own offset."""
    for e in entries(log, offset):
        if e.get("what") == what and _of(e, slug):
            return e
    raise SystemExit(f"{log}: no {what} line for {slug}_2027.rvt from byte {offset}")


def check_line(log: Path, slug: str, offset: int = 0) -> dict:
    return first_line(log, slug, "check_project", offset)


def inside_record(entry: dict) -> dict:
    """What Read inside logs of why rooms, stairs and guards weren't read, and what Revit's layer saw of the stairs
    and the enclosed areas (the evidence EVAL.md's reader findings cite; RecordHouses.cs's read_interior line)."""
    layer = entry.get("revit_layer") or []
    return {"document": entry.get("document"), "read_s": entry.get("read_s"),
            **{k: entry.get(k) or [] for k in ("rooms_not_read", "stairs_not_read", "guards_not_read", "doors_not_read",
                                                 "openings_not_read", "level_conflicts")},
            "unknown_spaces": len(entry.get("unknown_spaces") or []), "routes": entry.get("routes") or [],
            "stair_candidates": entry.get("stair_candidates") or [],
            "revit_layer_stairs": [line for line in layer if line.startswith(("stair ", "stairs:", "railings:"))],
            "revit_layer_enclosed_areas": [line for line in layer if line.startswith("enclosed areas on ")]}


def recorded_request(entry: dict) -> dict:
    """The check_site request the add-in sent, as the worker gets it (the log keeps its site, facts and interior)."""
    if not entry.get("request"):
        raise SystemExit("the check_project line holds no request: " + json.dumps(entry.get("missing") or entry.get("error")))
    sent = json.loads(entry["request"])
    return {"id": 1, "cmd": "check_site", "protocol": PROTOCOL, **sent}


def read_record(entry: dict) -> dict:
    """What the read took and left out, from the check_project line (never the answer itself)."""
    keep = ("read_s", "check_s", "anyway", "missing", "not_stated", "notes", "route_notes", "read_steps", "state",
            "summary", "document")
    return {k: entry[k] for k in keep if k in entry}


def digest(result: dict) -> dict:
    """The answer, small enough to pin: which code governs, the summary (zoning's words and egress's), and each egress
    rule's rows counted by outcome. The zone is an Ithaca stand-in (zoning is out of this eval), but its summary is
    pinned again since Europa's lot gives one zoning answer on Linux and on Windows (EVAL.md bug 6, fixed by #404). A
    change here is a change to look at and record, never the statements adjusted."""
    egress = result.get("egress") or {}
    rows = collections.defaultdict(collections.Counter)
    for r in egress.get("rows") or []:
        rows[r["rule"]][r["outcome"]] += 1
    whole = {k: v for k, v in sorted((egress.get("results") or {}).items())}
    summary = result.get("summary") if isinstance(result.get("summary"), dict) else {}
    return {"which_code": {k: (result.get("which_code") or {}).get(k) for k in ("code", "why")},
            "summary": {k: summary.get(k) for k in ("state", "text")},
            "egress_rows": {rule: dict(sorted(c.items())) for rule, c in sorted(rows.items())},
            "egress_results": whole}


LABEL_WORDS = {"match": "match", "real_finding": "real finding", "code_changed": "code changed since 2010",
               "gordium_bug": "Gordium bug", "cant_tell": "can't tell"}
AGREE_WORDS = {"yes": "agree", "no": "disagree", "input": "Setup input"}


def _cell(text: str) -> str:
    return " ".join(str(text).split()).replace("|", "\\|")


def grade_table(slug: str) -> str:
    """The model's grade table for EVAL.md: each statement's own words (statements.yaml), Gordium's answer and the
    grade (grades.yaml), in the key's order."""
    words = {s["id"]: s["words"] for s in
             yaml.safe_load((FOLDER / slug / "statements.yaml").read_text(encoding="utf-8"))["statements"]}
    rows = ["| Statement | The architect's words | Gordium's answer | Agree? | Label | Evidence |",
            "|---|---|---|---|---|---|"]
    for g in yaml.safe_load((FOLDER / slug / "grades.yaml").read_text(encoding="utf-8"))["grades"]:
        rows.append(f"| `{g['id']}` | {_cell(words[g['id']])} | {_cell(g['gordium'])} | {AGREE_WORDS[g['agree']]} | "
                    f"{LABEL_WORDS[g['label']]} | {_cell(g['why'])} |")
    return "\n".join(rows)


def rendered(text: str) -> str:
    """EVAL.md with each <!-- grades:<slug> --> ... <!-- /grades --> block holding the model's grade table."""
    def one(m):
        return f"<!-- grades:{m.group(1)} -->\n{grade_table(m.group(1))}\n<!-- /grades -->"
    return re.sub(r"<!-- grades:(\w+) -->.*?<!-- /grades -->", one, text, flags=re.S)


def answer(request: dict) -> dict:
    from design_checker.__main__ import answer as worker_answer
    got = worker_answer(json.loads(json.dumps(request)))
    if got.get("ok") is not True:
        raise SystemExit(json.dumps(got)[:2000])
    return got["result"]


def _dump(path: Path, data, as_json: bool = False) -> None:
    if as_json:
        path.write_text(json.dumps(data, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    else:
        path.write_text(yaml.safe_dump(data, sort_keys=False, allow_unicode=True, width=120), encoding="utf-8",
                        newline="\n")


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest="cmd", required=True)
    r = sub.add_parser("requests")
    r.add_argument("slug", choices=sorted(MODELS))
    r.add_argument("--trial", type=Path, required=True)
    r.add_argument("--original", type=Path, required=True)
    x = sub.add_parser("extract")
    x.add_argument("slug", choices=sorted(MODELS))
    x.add_argument("log", type=Path)
    x.add_argument("which", choices=PASSES)
    x.add_argument("--offset", type=int, default=0)
    sub.add_parser("render")
    rp = sub.add_parser("replay")
    rp.add_argument("slug", choices=sorted(MODELS))
    rp.add_argument("which", choices=PASSES)
    i = sub.add_parser("inside")
    i.add_argument("slug", choices=sorted(MODELS))
    i.add_argument("log", type=Path)
    i.add_argument("--offset", type=int, default=0)
    a = p.parse_args(argv)
    if a.cmd in ("replay", "extract"):     # every law certificate current first, as goldens does (GOD-185)
        from design_checker.recorders import publish_first
        publish_first()
    if a.cmd == "replay":
        for line in rerecord(a.slug, a.which):
            print(line)
        return 0
    if a.cmd == "inside":
        _dump(FOLDER / a.slug / "revit_read_inside.yaml", inside_record(first_line(a.log, a.slug, "read_interior", a.offset)))
        print(f"wrote {FOLDER / a.slug / 'revit_read_inside.yaml'}")
        return 0
    if a.cmd == "render":
        path = FOLDER / "EVAL.md"
        path.write_text(rendered(path.read_text(encoding="utf-8")), encoding="utf-8", newline="\n")
        print(f"wrote the grade tables into {path}")
        return 0
    if a.cmd == "requests":
        a.trial.mkdir(parents=True, exist_ok=True)
        if a.original.name != MODELS[a.slug]:
            raise SystemExit(f"{a.original.name} isn't {a.slug}'s model ({MODELS[a.slug]})")
        shutil.copyfile(a.original, a.trial / f"{a.slug}_original.rvt")      # the original itself is never opened
        _dump(a.trial / f"{a.slug}_upgrade.json", upgrade_request(a.slug, a.trial), as_json=True)
        for which in PASSES:
            _dump(a.trial / f"{a.slug}_check_{which}.json", check_request(a.slug, a.trial, which), as_json=True)
        print(f"wrote {a.slug}_upgrade.json and {a.slug}_check_<pass>.json under {a.trial}")
        return 0
    record(check_line(a.log, a.slug, a.offset), a.which, FOLDER / a.slug)
    print("replayed: the same as Revit's answer")
    print(f"wrote {FOLDER / a.slug}")
    return 0


def changes(old: dict, new: dict) -> tuple[list, list]:
    """What a newer checker changed in a recorded digest: (rules it added, each with its outcomes; rules whose recorded
    outcomes changed). The summary's words and counts follow from them, so they aren't listed."""
    added, changed = [], []
    for part in ("egress_rows", "egress_results"):
        for rule in sorted(set(old[part]) | set(new[part])):
            if rule not in old[part]:
                added.append(f"{part}: {rule} added: {new[part][rule]}")
            elif old[part][rule] != new[part].get(rule):
                changed.append(f"{part}: {rule}: {old[part][rule]} -> {new[part].get(rule)}")
    if old["which_code"] != new["which_code"]:
        changed.append(f"which_code: {old['which_code']} -> {new['which_code']}")
    return added, changed


def rerecord(slug: str, which: str, replay=None) -> list:
    """The committed request replayed on today's checker, its digest written again, but only where the checker added
    rules: a recorded rule whose outcomes or the code decision changed is refused, to be looked at and explained."""
    path = FOLDER / slug / f"gordium_result_{which}.yaml"
    request = json.loads((FOLDER / slug / f"revit_request_{which}.json").read_text(encoding="utf-8"))
    got = (replay or answer)(request)
    from design_checker.recorders import refuse_dropped
    refuse_dropped(got, "today's checker's answer to the recorded request")      # nothing written (GOD-185)
    new = digest(got)
    added, changed = changes(yaml.safe_load(path.read_text(encoding="utf-8")), new)
    if changed:
        raise SystemExit("a recorded rule changed (look, explain, then record again):\n" + "\n".join(changed))
    _dump(path, new)
    return added or ["no change"]


def record(entry: dict, which: str, out: Path, replay=None) -> dict:
    """Writes the pass's request, read record and answer digest into `out`, only once the request replays on today's
    checker (`replay`, the worker's answer) to the answer Revit got: a replay that differs writes nothing (review
    rounds 3 and 4)."""
    request = recorded_request(entry)
    # the log's answer, read one way (GOD-187); imported here, after the own-checkout guard ran, never at the top: a
    # copy of this script run from another checkout stops with the guard's words, not a missing sibling (GOD-185)
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    from compare_check_result import BadResult, logged_answer
    try:
        sent = logged_answer(entry)                     # its answer file, or the answer in the line (GOD-187)
    except BadResult as e:
        raise SystemExit(str(e)) from None
    if not isinstance(sent, dict):
        raise SystemExit("the check_project line holds no answer to compare the replay with")
    from design_checker.recorders import refuse_dropped
    refuse_dropped(sent, "the answer Revit got")          # Revit's worker short of a law: never recorded (GOD-185)
    got = (replay or answer)(request)
    refuse_dropped(got, "today's checker's answer to the recorded request")      # nothing written (GOD-185)
    replayed = digest(got)
    if digest(sent["result"] if isinstance(sent.get("result"), dict) else sent) != replayed:
        raise SystemExit("the replayed answer differs from the one Revit got: look before recording")
    _dump(out / f"revit_request_{which}.json", request, as_json=True)
    _dump(out / f"revit_read_{which}.yaml", read_record(entry))
    _dump(out / f"gordium_result_{which}.yaml", replayed)
    return replayed


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    sys.exit(main())
