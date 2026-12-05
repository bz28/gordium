"""How many distinct questions the Revit pane asks, with design development's topics on and with every topic on, for
the four-unit apartment and a house (docs/decisions/2026-12-04_check_first_topics.md: the measure of "questions only
for the ticked topics"). The pane's own Revit-free code counts them (tools/question_counts, Gordium.Revit.Reading),
from the checker's own answers, made here:

- the four-unit apartment: Ben's 2026-11-23 Revit request (test_data/test_sites/new_york/ithaca_city/four_unit_apartment),
  zone R-3a, multiple-family dwelling, nothing else stated;
- a house: the same lot and request, the use a one-family detached dwelling, and the inside of the two-story house the
  add-in recorded in Revit (test_data/interior_houses/recorded/revit/2_two_story_small_window.json: three bedrooms, a
  stair), so the Residential Code governs.

A question is counted once however many places ask it: the questions card's ("Answer N questions about the project")
and the Setup form's optional facts not stated, a question and a fact on the same mark being one. "Folded" counts the
questions put under "N more for topics that are off" (never dropped). Run from the repository folder:

    python apps/revit_addin/tools/evals/question_counts.py [--src <a checkout's apps/revit_addin/src>]

--src counts with another checkout's pane code (main's, for a before-and-after); the answers are made by whichever
checker Python imports. Prints one line per building and choice, and the table the PR's Test Plan quotes.
"""

from __future__ import annotations

import argparse
import copy
import json
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[4]
SITES = REPO / "test_data/test_sites/new_york/ithaca_city"
REQUEST = SITES / "four_unit_apartment/revit_check_site_request.json"
HOUSE_INSIDE = REPO / "test_data/interior_houses/recorded/revit/2_two_story_small_window.json"
TOOL = REPO / "apps/revit_addin/tools/question_counts"
CHOICES = ("design_development", "all")


def requests() -> dict[str, tuple[dict, str, str]]:
    """Each building: (its Revit request, its zone, its use)."""
    apartment = json.loads(REQUEST.read_text(encoding="utf-8"))
    house = copy.deepcopy(apartment)
    house["facts"]["use"] = "one_family_detached"
    house["interior"] = json.loads(HOUSE_INSIDE.read_text(encoding="utf-8"))["interior"]
    return {"four_unit_apartment": (apartment, "R-3a", "multiple_family"),
            "house": (house, "R-3a", "one_family_detached")}


def answered(request: dict) -> dict:
    """The checker's answer, every law published first (a law with no current certificate gives no rules)."""
    from rule_format.published import ensure
    unpublished = ensure()
    if unpublished:
        raise SystemExit("a rulebook isn't published: " + "; ".join(unpublished))
    from design_checker.__main__ import answer
    got = answer(request)
    if not isinstance(got, dict) or got.get("ok") is not True:
        raise SystemExit(f"the checker gave no result: {json.dumps(got)[:1000]}")
    return got


def counts(path: Path, zone: str, use: str, src: Path | None) -> list[dict]:
    cmd = ["dotnet", "run", "--project", str(TOOL), "-c", "Release"]
    if src is not None:
        cmd.append(f"-p:GordiumSrc={src}")
    cmd += ["--", str(path), zone, use, *CHOICES]
    out = subprocess.run(cmd, cwd=REPO / "apps/revit_addin", capture_output=True, text=True, check=False)
    if out.returncode != 0:
        raise SystemExit(f"the count failed:\n{out.stdout}\n{out.stderr}")
    return [json.loads(line) for line in out.stdout.splitlines() if line.startswith("{")]


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--src", type=Path, help="another checkout's apps/revit_addin/src (the pane code that counts)")
    args = parser.parse_args(argv)
    rows = []
    with tempfile.TemporaryDirectory() as tmp:
        for name, (request, zone, use) in requests().items():
            path = Path(tmp) / f"{name}.json"
            path.write_text(json.dumps(answered(request)), encoding="utf-8")
            for c in counts(path, zone, use, args.src):
                rows.append((name, c))
                print(json.dumps({"building": name, **c}))
    print("\n| Building | Topics on | Questions asked | Folded under topics off |\n|---|---|---|---|")
    for name, c in rows:
        print(f"| {name.replace('_', ' ')} | {'Design development' if c['topics'] == 'design_development' else 'All'} "
              f"| {c['asked']} | {c['folded']} |")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
