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
questions put under "N more for topics that are off" (never dropped). Two steps, from the repository folder (a script
under apps/ starts no process, so none can open a console window on Windows: test_check.py's rule): this makes the
answers and their manifest, then the counting tool reads them and prints one line per building and choice, and the
table the PR's Test Plan quotes:

    python apps/revit_addin/tools/evals/question_counts.py <out folder>
    dotnet run --project apps/revit_addin/tools/question_counts -c Release -- <out folder>/manifest.json

The answers are made by this checkout's checker (the tool stops when Python imports another checkout's: run that
checkout's own copy for its answers); `-p:GordiumSrc=<a checkout's apps/revit_addin/src>` on the second step counts
with another checkout's pane code (main's, for a before-and-after).
"""

from __future__ import annotations

import argparse
import copy
import json
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[4]
SITES = REPO / "test_data/test_sites/new_york/ithaca_city"
REQUEST = SITES / "four_unit_apartment/revit_check_site_request.json"
HOUSE_INSIDE = REPO / "test_data/interior_houses/recorded/revit/2_two_story_small_window.json"
CHOICES = ["design_development", "all"]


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
    from design_checker.recorders import refuse_dropped
    got = answer(request)
    if not isinstance(got, dict) or got.get("ok") is not True:
        raise SystemExit(f"the checker gave no result: {json.dumps(got)[:1000]}")
    refuse_dropped(got)                  # an answer short of a law: never written (GOD-185)
    return got


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("out", type=Path, help="the folder the answers and manifest.json are written to")
    args = parser.parse_args(argv)
    args.out.mkdir(parents=True, exist_ok=True)
    manifest = []
    for name, (request, zone, use) in requests().items():
        path = args.out / f"{name}.json"
        path.write_text(json.dumps(answered(request)), encoding="utf-8")
        manifest.append({"building": name, "file": str(path.resolve()), "zone": zone, "use": use, "topics": CHOICES})
    (args.out / "manifest.json").write_text(json.dumps(manifest, indent=1), encoding="utf-8")
    print(f"wrote {len(manifest)} answers and {args.out / 'manifest.json'}")
    return 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    sys.exit(main(sys.argv[1:]))
