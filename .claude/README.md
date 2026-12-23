# Gordium slash commands

The commands in `commands/`, tailored to this repo (this index lives here, not in `commands/`, so it doesn't become a `/README` command).

**Name clashes:** a personal command in `~/.claude/commands/` with the same name takes precedence over these. To use Gordium's versions, remove or rename the personal ones with the same names (`autopilot`, `debug`, `explain-simple`, `implement`, `plan`, `review`).

| Command | When to use |
|---|---|
| `/plan` | Before building anything non-trivial: approaches, recommendation, evals. No code. |
| `/implement` | Build commit by commit; large changes get a `/review` round before they're committed. |
| `/autopilot` | Run a scoped PR stack end to end; approval at merge (who merges: CLAUDE.md, Git workflow). |
| `/review` | Loop: cold reviewer + skeptics per finding (2 for false-pass risk, 1 for UI or wording), fix every confirmed finding with a pinned test, until a round comes back clean (cap 4). Runs `workflows/review-loop.js`. |
| `/debug` | Something is wrong: find the root cause, propose a fix. |
| `/explain-simple` | Plain-English summary for architects and shareholders. |

**Loop per PR:** `/plan` → (Ben approves) → `/implement` or `/autopilot` → `/review` → `/explain-simple` → merge (the cloud orchestrator for a PR with no live Revit checks, the Windows orchestrator for one with them, after its live Revit eval; never with a confirmed review finding open; CLAUDE.md, Git workflow).

Every command follows `CLAUDE.md`: the six core principles, the git workflow, and "resolve before asking" (never guess a zoning or egress interpretation; research it, then ask the architects what is still unclear).
