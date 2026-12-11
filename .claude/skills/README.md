# Project skills

Skills here load in every Claude Code session on this repo, local or cloud, and run as `/<name>` commands.

## Own skills
- `start-feature`: sync `main` from origin, delete other local branches, optionally create the next feature branch.
- `push-feature`: commit and push a feature's changes, then offer a PR. On `feat/` branches it asks whether the feature is ready for implementation and labels the draft PR `pipeline:ready` or `pipeline:draft`.
- `auto-pipeline`: the scheduled cloud run's driver (prompt `/auto-pipeline`). Claims one `pipeline:ready` feature, runs `feature-implementation`, `review-feature` and `acceptance-verification` on it, each in its own subagent, routing with `sdlc-orchestrator`'s rules. Labels the PR `pipeline:done` or `pipeline:blocked` and notifies. Guarded by `scripts/guard-auto-pipeline.sh`.
- `sync-notion`: push `docs/` to Notion.
- `html-flow-diagram`: interactive HTML flow diagrams (used by `detailed-design`).
- `clarify-feature`: first step per feature. Business-only Q&A with the user (both ways), writes `docs/features/FEAT-NNN-<slug>/feature-spec.md` (user stories, business rules, business acceptance criteria), amends the SRS when an answer changes a requirement, and ends with the user's sign-off (`Status: Agreed`). `/detailed-design` does not start without it.
- `review-feature`: the stage between `feature-implementation` and `acceptance-verification`. Reviews the feature's diff (correctness via the built-in `/code-review`, plus project rules and design conformance in a fresh subagent), triages every finding as Fix / Reject / Escalate, fixes the real ones under feature-implementation's disciplines, re-reviews the fix commits once, and writes `docs/features/FEAT-NNN-<slug>/code-review.md`. A Closed file makes the feature **reviewed**; acceptance does not start without it.
- `learn`: optional, after a feature is built. Writes interview-ready learning notes to `docs/learning/` (per-feature wrap-up, shared concept notes, question bank), asks which concepts to dig into next, and runs a graded quiz. Never gates the loop.

## From agentic-sdlc-kit
These 12 skills are copied from [agentic-sdlc-kit](https://github.com/zeeshanhanif/agentic-sdlc-kit) 2.0.7 (upstream commit `20f1c37`), Apache-2.0 (see `agentic-sdlc-kit.LICENSE` and `agentic-sdlc-kit.NOTICE`):
acceptance-verification, detailed-design, feature-implementation, implementation-planning, initial-deployment, pipeline-verify, project-scaffolding, requirements-engineering, sdlc-orchestrator, software-architecture, ui-design, ux-foundations.

They are copied so cloud sessions get the same skills as this project's local setup, for example `/feature-implementation FEAT-002`.

**Local changes** (not upstream): `detailed-design`, `ui-design` and `software-architecture` carry project changes (HTML flow diagrams, the design-canvas review artifact, and related references). `detailed-design`, `sdlc-orchestrator`, `acceptance-verification` and `feature-implementation` also carry the `clarify-feature` split (detailed-design's signed-off `feature-spec.md` gate, §6 as an AC mapping, the **clarified** stage). `sdlc-orchestrator` also offers `/learn` after a feature is verified. `sdlc-orchestrator`, `acceptance-verification`, `feature-implementation` and `pipeline-verify` also carry the `review-feature` stage (the **reviewed** stage, acceptance gated on a Closed `code-review.md`, rework routed through a delta review). `detailed-design`, `feature-implementation` and `acceptance-verification` also read `docs/repo-structure.md` and `docs/dev-standards.md`, and let a written rule win over older code that breaks it. Keep those when refreshing.

**Refreshing from upstream:** diff the upstream `skills/` folder against these copies, take the upstream changes, keep the local changes listed above, and update the version and commit here.

If the agentic-sdlc-kit plugin is also enabled on your machine, the same skills appear twice (`agentic-sdlc-kit:<name>` and `<name>`). Disable the plugin to keep one version.
