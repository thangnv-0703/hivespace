# Review Guide

How Phase 2 produces findings. Two reviewers, both outside the context that
wrote the code, then one merged list.

## The commit range

- **Full**: `BASE=$(git merge-base main HEAD)`; range `BASE..HEAD`.
- **Delta**: `<last round's head SHA>..HEAD`, read from the rounds table in
  `code-review.md`.

Limit to the feature's own changes. Doc-only commits (`docs/`) are skipped
by both reviewers except where code must match them.

## Reviewer 1 — correctness (`/code-review`)

Invoke the built-in skill on the range at level `high`, for example
`/code-review high <BASE>..HEAD` (or the branch when the range is the whole
branch). Keep its findings as reported: file, line, summary, failure
scenario. Do not use `--fix`: fixing happens after triage, here.

## Reviewer 2 — project rules and design conformance (fresh subagent)

Spawn one `general-purpose` subagent with this prompt (fill the brackets):

> You are reviewing the code of [FEAT-NNN] in the HiveSpace repo at
> [repo path], commit range [range] (`git diff [range]`). You did not write
> it. Report only real problems in the changed lines, each with file:line, the rule
> or design section it breaks, and a concrete failure scenario. Do not fix
> anything. Check two things:
>
> **A. Project rules.** Read `AGENTS.md` (boundary rules),
> `docs/dev-standards.md` and `docs/repo-structure.md` §4. Check in
> particular: money as amount plus currency; stable error codes from
> `contracts/`; idempotency where the design calls for it; tracing; server-
> side authorization; the event envelope with outbox and inbox; updates use
> PUT, never PATCH (§6.7); one port per file under `Application/Abstractions/`;
> layer and cross-service boundaries; generated code not edited by hand;
> contract-first (a changed endpoint, message or event has its `contracts/`
> change in the range or already on main). A written rule wins over older
> code that breaks it.
>
> **B. Design conformance.** Read
> `docs/features/[FEAT-NNN-slug]/technical-design.md` §3–§5 and
> `ui-design.md`. Compare what was built against the contracts (paths,
> shapes, status and error codes), the schema (tables, columns, indexes,
> migrations) and the components. UI code must use design tokens
> (`docs/tokens.json`), never raw colour/spacing/type values.
>
> Return a list: `axis (rules|design) · severity (high|medium|low) ·
> file:line · summary · failure scenario · rule/section`. Return an empty
> list if you find nothing. No praise, no style nits that no written rule
> covers.

## Merging

- One finding per real problem: when both reviewers report the same cause,
  keep one row and note both axes.
- Drop anything that repeats a finding already **Rejected** in
  `code-review.md` unless the code at that spot changed since.
- Number new rows `CR-<n>` after the highest existing ID.
- Axis values: `correctness`, `rules`, `design`.
- Severity: **high** (wrong data, money, stock, payment, security, a
  contract break), **medium** (a real bug or rule break with limited
  impact), **low** (a rule break with no behavioural effect).
