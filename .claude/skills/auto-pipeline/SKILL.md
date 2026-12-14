---
name: auto-pipeline
description: Unattended driver for the scheduled cloud run. Picks one feature whose draft PR is labelled pipeline:ready, claims it, and runs feature-implementation, review-feature and acceptance-verification on it, each stage in its own subagent so contexts stay isolated, routing outcomes with sdlc-orchestrator's rules. Ends with the PR marked ready for review and labelled pipeline:done, or labelled pipeline:blocked with a comment saying why, and a push notification either way. One feature per run. Trigger only on /auto-pipeline (the scheduled cloud task's prompt); for interactive work use sdlc-orchestrator.
---

# Auto-pipeline (scheduled cloud run)

A thin, unattended driver. It does no stage's work and no design: it selects, claims, invokes stage skills in subagents, reads their results from disk, and reports. Nobody is watching the run, so every stop leaves a label, a PR comment and a notification behind, and nothing ever waits for an answer.

The status of a feature lives in labels on its draft PR (set by `/push-feature`, see its step 7): `pipeline:draft` (ignored), `pipeline:ready` (pick up), `pipeline:running` (claimed by a run), `pipeline:blocked` (stopped, waiting for the user), `pipeline:done` (verified).

**Never:** merge a PR or enable auto-merge, touch any branch or PR other than the claimed one, handle more than one feature, force-push, run `/learn`, edit `docs/srs.md`, `docs/architecture.md` or an ADR, or answer a stage's question on the user's behalf. The hook `scripts/guard-auto-pipeline.sh` enforces most of this; do not try to get around it, and treat a block as a stop condition.

**GitHub calls:** use `gh api` (REST) only, as written below. `gh pr` needs GraphQL, which cloud sessions refuse with a 403. `{owner}/{repo}` is literal; `gh` fills it in.

## 1. Preflight

Run this first, before anything else:

```bash
bash scripts/auto-pipeline-preflight.sh
```

- **Exit code non-zero:** stop at once. Do not claim and do not continue on your own judgment. Notify with the script's `FAIL` lines (step 6, notification only) and end the run. The script checks GitHub API access with push permission and Docker.
- **It prints a claim:** this run already claimed a feature. Continue with that one from step 4 instead of claiming another.
- Do not use `gh auth status` to judge GitHub access. In cloud sessions it reports the stand-in `GH_TOKEN` as invalid even though API calls work through the proxy. The script tests the API itself.
- Report preflight as passed only when the script exited 0, and quote its output.

## 2. Select

```bash
gh api 'repos/{owner}/{repo}/pulls?state=open&per_page=100' --jq '.[] | {number, branch: .head.ref, title, labels: [.labels[].name]} | select(any(.labels[]; startswith("pipeline:")))'
```

- A `pipeline:running` PR means another run may still be working. If its branch's newest commit (`git log -1 --format=%cI origin/<branch>`) is more than 12 hours old, notify the user that it looks stuck (PR link, last commit time). Never take it over. Either way, carry on with the ready list.
- No `pipeline:ready` PR: say so in one line and end. No notification.
- Several: take the one whose `FEAT-NNN` (from the branch `feat/NNN-<slug>`) comes first in `docs/implementation-plan.md` §4 Build Sequence (the phase table, read left to right, top to bottom). A FEAT the table does not list goes last, lowest number first.

## 3. Claim

```bash
bash scripts/auto-pipeline-claim.sh <pr>
```

It writes the claim file, checks out `feat/NNN-<slug>` from origin and relabels `pipeline:ready` → `pipeline:running`. If it refuses, report why and stop. If it fails after writing the claim, go to step 6 as a stop.

## 4. Stage loop

Compute the stage from disk with the table in `.claude/skills/sdlc-orchestrator/references/routing-guide.md` (Stage detection), on the claimed branch only. Expected entry stages: **ui-designed**, **developer-done** (a run that stopped mid-cycle) or **reviewed**. Anything earlier (planned, clarified, designed) is a stop: the PR was marked ready too soon.

For each stage, start **one subagent** (`general-purpose`, foreground) with a self-contained prompt, passing the `model` and `effort` from the table. Wait for it, then trust disk, not its report.

| Stage | Subagent runs | Model / effort | Done when (read from disk) |
| :-- | :-- | :-- | :-- |
| ui-designed | `/feature-implementation FEAT-NNN` | `sonnet` / `medium` | tasks.md fully checked |
| developer-done | `/review-feature FEAT-NNN` (delta mode after rework) | `opus` / `high` | code-review.md `Status: Closed` |
| reviewed | `/acceptance-verification FEAT-NNN` | `sonnet` / `high` | acceptance-report.md with a latest verdict |

The user chose these per stage (2026-12-11). Sonnet builds from the reviewed design. Opus reviews the code, so the implementer is checked by a different, stronger model. Acceptance stays on Sonnet at high effort until the user's PR reviews show it missing gaps between tests and criteria. Rework rounds use the same row as the stage they re-run. The driver itself runs on the scheduled task's model (Sonnet, medium).

Every subagent prompt says:
- You are in an unattended cloud run on branch `feat/NNN-<slug>` (PR #N). Stay on it. Commit as the skill says; `git push` after each commit.
- Nobody can answer questions. Where the skill would ask the user, do not guess: stop, leave the state on disk the skill's own rules require (WIP note, Open escalation, verdict), push, and report what needs the user.
- Do not merge, do not touch other branches or PRs, do not run `/learn`.
- Report in under 15 lines: outcome, commits pushed, and any stop reason with the file that records it.

After each subagent:
1. `git status` must be clean and `git log origin/<branch>..HEAD` empty. If not, `git push` (never force). Uncommitted leftovers are a stop.
2. Recompute the stage and route per `routing-guide.md` (Outcome routing):
   - Moved forward → next stage.
   - **Verified** → step 5.
   - **Rework verdict** → implementation subagent with the acceptance report as the work order, then a delta review subagent, then acceptance again. At most **2** rework rounds; a third Rework verdict is a stop.
   - **Blocked task, review escalation, design-defect verdict, a stage that did not move, or a subagent that asked a question** → stop (step 6).

## 5. Finish: verified

1. Refresh the PR body with `/push-feature` step 7's rules (title, `.github/PULL_REQUEST_TEMPLATE/feature.md`, body filled from the diff and the feature folder, attribution line). Write the body to a temp file; `gh api -X PATCH 'repos/{owner}/{repo}/pulls/<pr>' -f title='<title>' -F body=@<file>`.
2. Mark it ready for review (a route of the cloud proxy; plain REST has none): `gh api -X POST 'repos/{owner}/{repo}/pulls/<pr>/ccr/ready_for_review'`
3. `gh api -X PUT 'repos/{owner}/{repo}/issues/<pr>/labels' -f 'labels[]=pipeline:done'` (replaces `pipeline:running`)
4. Notify: `FEAT-NNN verified: PR #N ready for review <url>`, plus the stages run and the rework rounds.

## 6. Finish: stopped

1. `gh api -X POST 'repos/{owner}/{repo}/issues/<pr>/comments' -F body=@<file>`, with:
   - the stage where it stopped and the reason
   - the file and section that record it (tasks.md WIP note, code-review.md row, acceptance-report.md verdict)
   - what the user has to do: fix it, then run `/push-feature` and choose **Ready** to re-queue
2. `gh api -X PUT 'repos/{owner}/{repo}/issues/<pr>/labels' -f 'labels[]=pipeline:blocked'` (replaces `pipeline:running`). Skip this if nothing was claimed.
3. Notify: `FEAT-NNN stopped at <stage>: <reason>. <PR url>`.

**Notify** means the `PushNotification` tool when the session has it (load it with ToolSearch). If it does not, the PR comment above is the notification: GitHub emails the PR author. For a preflight stop with no PR, the final message of the run carries it.

If a GitHub call in step 5 or 6 fails, do the remaining ones anyway, always notify, and name the failed call and the label the PR still has.

## 7. Report

End the run with a short summary: the selected PR (or "nothing ready"), the stages run, the final label, and the PR link.
