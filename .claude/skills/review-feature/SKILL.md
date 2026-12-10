---
name: review-feature
description: >-
  Reviews a developer-done feature's code and fixes what the review rightly
  finds — the stage between feature-implementation and acceptance-verification
  in the per-feature loop. Reviews the feature's diff on three axes:
  correctness (the built-in /code-review), project rules (dev-standards,
  repo-structure, boundary rules, contract-first) and design conformance
  (technical-design contracts, schema, components; tokens in UI), the last two
  in a fresh subagent so the reviewer is not the implementer. Then reviews the
  review: every finding is checked against the code and gets a verdict — Fix,
  Reject (with a reason) or Escalate (design-changing, to detailed-design's
  amendment path). Fixes follow feature-implementation's disciplines (failing
  test first, bounded attempts, no fake green, a commit per fix), then one
  delta re-review of the fix commits. Writes
  docs/features/FEAT-NNN-<slug>/code-review.md; a Closed file makes the
  feature **reviewed**. Trigger on "review FEAT-N", "code review the
  feature", "review and fix", "run the review stage", or /review-feature.
---

# Review Feature

The quality gate between *developer-done* and *verified*. Implementation
grades itself by its tests passing; acceptance audits behaviour against the
criteria. Neither reads the production code for bugs the tests miss, broken
project rules, or quiet drift from the design. This stage does, and then
fixes what it rightly finds.

Principles:

1. **Fresh eyes for the review, judgment for the fix.** The review runs in
   contexts that did not write the code: the built-in `/code-review` and a
   fresh subagent. The triage and fixes run here, against the code itself.
2. **Review the review.** A finding is a claim, not a work order. Each one is
   confirmed against the cited code (and, for behaviour, a failing test)
   before anything changes. False positives are rejected with a reason and
   recorded, so later rounds do not raise them again.
3. **The design stays sovereign.** A fix that would change a contract,
   schema, or acceptance criterion is an **escalation** to detailed-design's
   amendment path, never a quiet redesign (feature-implementation
   discipline 1).
4. **Fixes inherit implementation's disciplines.** Failing test first for
   behavioural bugs, the anti-fake-green rule, bounded attempts, this-finding
   scope, a commit per fix — as written in
   `../feature-implementation/references/failure-and-escalation.md`. Not
   restated here; read it.
5. **Bounded.** One full review, one fix pass, one delta re-review of the fix
   commits. Whatever remains is surfaced to the user, never ground through.
6. **Disk is the memory.** `code-review.md` holds the rounds (with SHAs),
   the findings and their verdicts. A new session resumes from it.

## Inputs

- **The feature folder** — `docs/features/FEAT-NNN-<slug>/`:
  technical-design.md (§3 contracts, §4 schema, §5 components, §6 criteria),
  ui-design.md, tasks.md (only to confirm developer-done), and
  `code-review.md` if a previous round exists.
- **The rules** — `docs/dev-standards.md`, `docs/repo-structure.md` §4, the
  boundary rules in `AGENTS.md`, `docs/design.md` + `docs/tokens.json` for UI.
- **The diff** — `git merge-base main HEAD` to `HEAD` (full mode), or the
  commits after the last round's head SHA (delta mode).
- **Commands** — run/test/lint commands from `AGENTS.md` and
  `docs/scaffold-notes.md`; the fix-attempt override if one is stated.

## Workflow

### Phase 1 — Locate the feature

The user names one (the only off-sequence path), or **compute the default:
walk the plan's build sequence; the first feature that is developer-done
(tasks.md fully checked), has no accepted acceptance report, and whose
`code-review.md` is missing or not Closed.** Announce it; never a menu. Not
developer-done → say so and stop (implementation finishes first). Already
Closed with no new code commits since its last round → say so; nothing to
review.

Mode: no `code-review.md` → **full**. A Closed file with code commits
(outside `docs/`) after its last round's head SHA (for example, a rework round from acceptance) →
**delta**. An Open file → resume at the first finding without a verdict, or
the first Fix not yet committed.

### Phase 2 — Review

Read `references/review-guide.md`. Over the mode's commit range:

1. **Correctness** — invoke the built-in `/code-review` at level `high` on
   the range. Never `max` or `ultra` unless the user asked for it.
2. **Project rules + design conformance** — one fresh `general-purpose`
   subagent with the prompt in the guide.

Merge and dedupe the findings, number them `CR-n` (continuing the file's
numbering), skip any that repeat a finding already Rejected, and record the
round and findings in `code-review.md` (`references/report-template.md`)
with `Status: Open`.

### Phase 3 — Triage (review the review)

Read `references/triage-and-fix.md`. For each new finding, read the cited
code and confirm the failure scenario; for a behavioural claim, write the
failing test that would prove it. Give it exactly one verdict — **Fix**,
**Reject** (one-line reason) or **Escalate** — and write it into the file
before fixing anything.

Any **Escalate** → file it toward detailed-design's amendment path (what the
design says, what the code does, the proposed change, which ACs/tasks it
touches), keep `Status: Open`, finish the Fix items that do not depend on
it, and stop with a pause naming the escalation.

### Phase 4 — Fix

One Fix finding at a time, in severity order: failing test first where the
finding is behavioural, fix the cause, run the feature's suite and the
boundary/lint rules, then commit `FEAT-NNN R<n>: <summary> (CR-<id>)` and
record the commit in the finding's row. Attempts are bounded as in
feature-implementation; an exhausted finding stays open with a WIP note in
`code-review.md`, a WIP commit (`FEAT-NNN R<n>: WIP — blocked, see
code-review.md`), and the stage stops blocked.

### Phase 5 — Re-review once

If Phase 4 made commits, run Phase 2 in **delta** mode over those commits
only, then Phase 3 and Phase 4 once for any new findings. Anything still
open after that is surfaced to the user with its finding row; do not start a
third round on your own.

### Phase 6 — Deliver

When every finding has a verdict, no Fix is uncommitted and no Escalate is
pending, set `Status: Closed`. Summarize: rounds, findings by verdict, the
fix commits, anything rejected that the user may want to look at. Handoff:
**acceptance-verification** audits the feature next.

## Scope boundaries

Does **not**: change contracts, schema, criteria or screens (escalate);
refactor beyond a finding's fix; fix pre-existing problems outside the
feature's diff (record them as Reject with "pre-existing, out of scope" and
mention them); write the RTM or the acceptance report; weaken a test.

## What good looks like

- `code-review.md` reads as the full story: what was found, what was true,
  what was fixed and where.
- Every Fix has a commit, and every behavioural Fix has a test that failed
  before it.
- Rejections have honest reasons; none of them is a real bug waved away.
- The fix commits touch only what their findings named.
- The loop never went past one re-review round without the user.
