# Triage and Fix

Phases 3 and 4. The review produced claims; this turns them into verdicts,
then into commits.

## Triage: one verdict per finding

Read the cited code first, at the cited line and around it. Then:

- **Fix** — the problem is real and fixing it keeps the design as written:
  the code is wrong, the design is right. Most correctness and rules
  findings land here.
- **Reject** — not a real problem, or not worth changing. Write the reason
  in one line, specific enough that a later reader agrees without
  re-investigating ("`price` is validated in the handler at X.cs:42 before
  this call"). Acceptable reasons: false positive (the failure scenario
  cannot happen, with why); pre-existing and outside this feature's diff;
  a style preference no written rule backs. "Low priority" alone is not a
  reason for a real bug.
- **Escalate** — real, but the fix would change a **contract shape, schema,
  acceptance criterion, or screen spec**, or the finding shows the design
  itself is wrong. Classify exactly as feature-implementation's divergence
  rule does (`../../feature-implementation/references/failure-and-escalation.md`,
  "Divergences"). File it toward detailed-design (or ui-design for screens).

Confirming a behavioural claim means writing the test that would fail if the
claim is true, in the feature's own suite and framework. If it passes, the
claim is false: **Reject**, citing the test (keep the test only if it adds
real coverage of a criterion; otherwise delete it before moving on). If it
fails, the finding is real and that test is the Fix's first step.

Write every verdict into `code-review.md` before the first fix. Triage and
fixing are separate passes so a fix never biases the verdict on the next
finding.

## Fix loop

Per Fix finding, highest severity first:

1. The failing test (from triage) is in place for behavioural findings.
   Rules and design findings with no behavioural effect need none, but the
   boundary/lint check that covers the rule must run.
2. Fix the cause, touching only what the finding names.
3. Run the feature's test suite and the boundary/lint rules (commands from
   `AGENTS.md`).
4. Green → commit `FEAT-NNN R<n>: <summary> (CR-<id>)`, where `<n>` is the
   review round, and write the short SHA into the finding's row.
5. Red → bounded attempts and the anti-fake-green rule, exactly as in
   `failure-and-escalation.md`. Exhausted → WIP note under the finding in
   `code-review.md`, WIP commit, stop the stage blocked.

A fix that turns out to need a design change mid-way becomes an
**Escalate**: revert the partial change, re-classify the row, stop.

## After the fix pass

All Fix rows committed → Phase 5 (one delta re-review of those commits).
Never mark the file Closed with an uncommitted Fix or a pending Escalate.
