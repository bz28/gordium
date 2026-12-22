<!-- Write so anyone can follow it: an architect, a shareholder, someone who has never coded.
     Define every technical word. Short sentences. Delete these comments. -->

## What this PR does

<!-- 2–3 sentences: the problem, and what this PR adds to solve it. -->

## Words used below

<!-- Every term a non-coder might not know, one plain sentence each, with an example. -->
- **Term:** meaning. Example: …

## What we built

<!-- Numbered, everyday language. One item per meaningful piece, not per file. -->
1. **Name:** what it is and why we need it.

## One example, start to finish

<!-- A real case walked through step by step, with real numbers. -->

## How we know it works

<!-- Tests run and their results, reviews, anything checked by hand. -->

## Not in this PR

<!-- What people might expect here but is coming later. -->

## Review rounds

<!-- One line per /review round: what was found, what was fixed. -->

## Before and after

<!-- Only for a change the architect can see: the screens before and after, side by side (pr_shots.py, a helper kept outside the repo in gordium_handoff_tools/, fills this in from CI's pane renders). -->

## Test Plan

- [ ] Targeted `pytest` for the touched packages (the full suite runs on GitHub CI)
- [ ] `python -m rule_format` (if rule data changed)
- [ ] GitHub checks green
- [ ] Review rounds until one comes back clean
- [ ] Full suite green on the draft (the `full-ci` label) before marking ready
- Live Revit checks: none <!-- or list each one left for the Windows side: a PR with live Revit checks is merged by the Windows orchestrator after its live Revit eval passes -->
