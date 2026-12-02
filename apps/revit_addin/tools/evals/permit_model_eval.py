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
    python permit_model_eval.py render
        writes each model's grade table into test_data/permit_models/EVAL.md (from grades.yaml and statements.yaml)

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
    """Each line of the trial log from byte `offset` on, as read (a line cut by the offset skipped)."""
    with log.open("rb") as f:
        f.seek(offset)
        if offset:
            f.readline()
        for raw in f:
            if raw.strip():
                yield json.loads(raw.decode("utf-8"))


def last_check(log: Path, slug: str, offset: int = 0) -> dict:
    found = None
    for e in entries(log, offset):
        if e.get("what") == "check_project" and str(e.get("file") or "").replace("\\", "/").endswith(f"/{slug}_2027.rvt"):
            found = e
            break                       # the first from the offset: each pass is extracted from its own offset
    if found is None:
        raise SystemExit(f"{log}: no check_project line for {slug}_2027.rvt")
    return found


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
    """The answer, small enough to pin: which code governs, the summary, and each rule's rows counted by outcome (egress
    and zoning). A change here is a change to look at and record, never the statements adjusted."""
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
    a = p.parse_args(argv)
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
    entry = last_check(a.log, a.slug, a.offset)
    out = FOLDER / a.slug
    request = recorded_request(entry)
    _dump(out / f"revit_request_{a.which}.json", request, as_json=True)
    _dump(out / f"revit_read_{a.which}.yaml", read_record(entry))
    sent = json.loads(entry["answer"]) if isinstance(entry.get("answer"), str) else entry.get("answer")
    replayed = digest(answer(request))
    _dump(out / f"gordium_result_{a.which}.yaml", replayed)
    if isinstance(sent, dict):
        same = digest(sent["result"] if isinstance(sent.get("result"), dict) else sent) == replayed
        print("replayed: " + ("the same as Revit's answer" if same else "DIFFERS from Revit's answer"))
    print(f"wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
