---
name: push-feature
description: Commit all pending changes for one feature (FEAT-NNN) or one fix/refactor/chore on its branch and push it to origin, then offer to open or update the pull request to main using the matching PR template. For feat/ branches it asks whether the feature is ready for implementation and labels the draft PR pipeline:ready or pipeline:draft for the scheduled cloud run (/auto-pipeline). Use when the user asks to commit or push a change ("push FEAT-002", "commit everything for the profile feature", "ship feature 3 to remote", "push this bug fix", "open a PR for this refactor") or runs /push-feature [FEAT-NNN] [commit message].
---

# Push a feature's changes

Arguments: `FEAT-NNN` (or a feature name) and an optional commit message. **Non-feature work** (fix, refactor, chore, docs, ci, perf, test): no `FEAT-NNN` is needed. The current branch `<type>/<slug>` (dev-standards §4.1) is the branch; skip the feature lookups in step 1, and use `<type>(<scope>): <summary> [<IDs>]` as the commit subject (IDs only when a requirement is involved). Run every git command from the repo root. This skill changes shared state (commits, pushes, PRs), so it shows what it will do before each outward step.

**Never:** `git reset --hard`, `git clean`, `git stash drop`, `git push --force` (or `--force-with-lease`), `--no-verify`, `git commit --amend`, a push to `main`, or a push to any remote other than `origin`. Never commit without first showing the file list.

## 1. Resolve the feature

- Normalize the argument to `FEAT-NNN` (three digits). A name instead of an ID: match it against the feature table in `docs/implementation-plan.md` and confirm the match.
- Slug: from the folder `docs/features/FEAT-NNN-<slug>/` if it exists, else the plan row's name in kebab-case.
- Branch: `feat/NNN-<slug>` (repo convention, e.g. `feat/001-register-and-sign-in`).
- No argument: take the feature from the current branch name (`feat/NNN-…`). Still unclear: ask which feature.
- Note the feature's FR IDs from its plan row; the PR title needs them (step 7).

## 2. Look before acting

Run `git fetch origin`, `git branch --show-current`, `git status --short`, and, if the branch already has an upstream, `git log --oneline @{u}..HEAD`.
Nothing to commit and nothing unpushed: say so and stop.

## 3. Get onto the feature branch

- **Already on it:** continue.
- **It exists** (local, or only as `origin/<branch>`): `git switch <branch>`. Uncommitted changes carry over. If git refuses (the switch would overwrite local changes), stop and report the files. Do not stash or discard anything.
- **It does not exist:**
  - If the current branch is another feature branch that is not yet in `origin/main` (`git merge-base --is-ancestor HEAD origin/main` fails), the pending work may build on it. Ask: **stack on `<current>`** (`git switch -c <branch>`, from the current HEAD; the PR base is then `<current>`) or **branch from main** (`git switch -c <branch> origin/main`).
  - Otherwise create it from `origin/main`: `git switch -c <branch> origin/main`.
  - If git refuses the switch from main because of conflicts with local changes, offer the stacked option instead or stop. Never force it.

## 4. Show and confirm the change set

List every modified, deleted and untracked file (`git status --porcelain=v1 -uall`), grouped by top-level folder, with counts.

Flag, and leave out unless the user says yes to each:
- **Secret-like files:** `.env*`, `*.pem`, `*.pfx`, `*.key`, `.claude/settings.local.json`, and any `appsettings*.json` or config whose diff adds a value under a key containing `Secret`, `Password`, `ApiKey` or `Token`.
- **Looks unrelated:** another feature's folder (`docs/features/FEAT-xxx-…` with a different number), build output (`bin/`, `obj/`, `dist/`, `node_modules/`, `.eslintcache`).

Ask once: commit everything listed (minus the flagged files), or exclude some. Stage the agreed files by explicit path: `git add -- <paths>` (this also stages deletions). Never `git add -A` or `git add .`.

## 5. Commit

- Message subject: the user's message if given, else `FEAT-NNN: <one-line summary drafted from the staged diff>` (repo history style, e.g. `FEAT-002: technical design, tasks and profile screen design`). Add the task ID when the change completes a task: `FEAT-NNN T5: …`.
- Body: a few lines on what changed, grouped by area, then the commit attribution lines the session's instructions give.
- Commit with a heredoc so the message keeps its lines.
- Hooks run. If one fails: report its output. Fix only what is inside the staged change and only with the user's agreement, re-stage, and make a **new** commit (no amend).

## 6. Push

- First push of the branch: `git push -u origin <branch>`. Later: `git push`.
- Rejected as non-fast-forward: show `git log --oneline HEAD..@{u}`, ask before `git pull --rebase`; on a no, stop and report. Never force.

## 7. Pull request (ask each time)

Check for an open PR: `gh pr list --head <branch> --state open --json number,url,title,isDraft,labels`.

**`feat/` branches: pipeline status.** The scheduled cloud run (`/auto-pipeline`) picks up draft PRs labelled `pipeline:ready` and runs implementation, review and acceptance on them. The labels are `pipeline:draft`, `pipeline:ready`, `pipeline:running`, `pipeline:blocked` and `pipeline:done`; a PR carries at most one.
- If the PR is labelled `pipeline:running`, a cloud run owns the branch. Say so (the push above may race with it), change no label, and go to step 8.
- If it is labelled `pipeline:done`, leave the label and offer only to update the PR body.
- Otherwise ask: **Ready for implementation**, **Still draft**, or **No PR now**.
  - **Ready** needs all of these committed on the branch: `docs/features/FEAT-NNN-<slug>/feature-spec.md` with `Status: Agreed`, plus `technical-design.md`, `tasks.md` and `ui-design.md` in the same folder. Check with `git show HEAD:<path>`. If any is missing, name it and offer only **Still draft** or **No PR now**.
  - **Ready** or **Still draft** with no PR yet: open it as a **draft** with the rules below and add `--draft --label pipeline:ready` (or `pipeline:draft`) to `gh pr create`.
  - **Ready** or **Still draft** with a PR: update its body with the rules below and swap the label in one call: `gh pr edit <n> --add-label pipeline:<ready|draft> --remove-label <the current pipeline:* label>`. Moving `pipeline:blocked` to `pipeline:ready` is how the user re-queues a feature after fixing what stopped it.
  - Never set `pipeline:running`, `pipeline:blocked` or `pipeline:done`; only the cloud run sets those.

**Other branches** (fix, refactor, chore…): ask **open PR** (or **update PR** when one exists) or **not now**.

Rules for opening or updating the PR:
- **Base:** `main`, or the parent branch when stacked in step 3.
- **Title** (dev-standards §4.2, CI checks it): `feat(<scope>): <feature name in lower case> [<FR IDs from the plan row>]`. Scope is the main service or folder touched (`identity`, `storefront`, `docs`…). For a docs-only change use `docs(<feature folder>)`. For fix/refactor/chore use that type, `<type>(<scope>): <summary>`, with `[IDs]` when a requirement is involved.
- **Template:** pick from the branch prefix: `feat/` → `.github/PULL_REQUEST_TEMPLATE/feature.md`; `fix/` → `fix.md`; `refactor/`, `chore/`, `docs/`, `ci/`, `perf/`, `test/` → `chore.md`. Unknown prefix: `.github/pull_request_template.md`.
- **Body:** read the chosen template and fill every section from the diff and, for features, the feature folder's `technical-design.md`, `tasks.md`, `ui-design.md` (link them). Keep the checklist boxes unchecked and the section headings intact; replace the HTML comments with content. End with the PR attribution line the session's instructions give.
- `gh pr create --base <base> --head <branch> --title … --body-file <tmp>` (or `gh pr edit <n> --body-file <tmp>` to update). Write the body to a file in the scratchpad, never inline.
- Do not enable auto-merge.

## 8. Report

Branch (and whether it was created or stacked), commit SHA and subject, number of files committed, push result, PR link if any, and every file left uncommitted with the reason.
