"""Proof that a change left every golden answer as it was but for parts it added (test_data/goldens: the checker's own
answers, design_checker/goldens.py): each case's answer now, with the named top-level parts taken away, is compared
with its answer at another commit, byte for byte (canonical JSON). Used by a PR that adds a part to the checker's
answer and must show no answer changed (docs/decisions/2026-12-04_check_first_topics.md: setup_fact_sets).

    git show origin/main:test_data/goldens/outputs.jsonl.xz > /tmp/main_outputs.jsonl.xz
    python apps/revit_addin/tools/evals/goldens_same_but.py /tmp/main_outputs.jsonl.xz setup_fact_sets

(The other commit's goldens are given as a file, taken out by git first: a script under apps/ starts no process, so
none can open a console window on Windows: test_check.py's rule.) Prints how many answers are byte-identical and how
many are once the parts are taken away; exits 1 naming any other.
"""

from __future__ import annotations

import json
import lzma
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[4]
OUTPUTS = "test_data/goldens/outputs.jsonl.xz"


def answers(blob: bytes) -> dict[str, str]:
    """{case: its canonical answer text}, from the goldens' one line per case ({"answer":…,"case":…})."""
    out = {}
    for line in lzma.decompress(blob).decode("ascii").splitlines():
        at = line.rfind(',"case":')
        out[json.loads(line[at + len(',"case":'):-1])] = line[len('{"answer":'):at]
    return out


def main(argv: list[str]) -> int:
    ref, added = argv[0], set(argv[1:])
    before = answers(Path(ref).read_bytes())
    now = answers((REPO / OUTPUTS).read_bytes())
    same, but, wrong = 0, [], sorted(set(before) ^ set(now))
    for case in sorted(set(before) & set(now)):
        if before[case] == now[case]:
            same += 1
            continue
        a, b = json.loads(now[case]), json.loads(before[case])
        if set(a) - set(b) <= added and {k: v for k, v in a.items() if k not in added} == b:
            but.append(case)
        else:
            wrong.append(case)
    print(f"{same} answers byte-identical to {ref}; {len(but)} identical once {', '.join(sorted(added))} is taken away"
          + "".join(f"\n  {c}" for c in but))
    for c in wrong:
        print(f"✗ {c}: differs from {ref} otherwise (or is new, or gone)")
    return 1 if wrong else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
