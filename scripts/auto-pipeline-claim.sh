#!/usr/bin/env bash
# Claims one feature PR for this auto-pipeline run: writes .git/auto-pipeline-claim (refuses if a claim already exists,
# so a run handles one feature), checks out the PR's feat/ branch, and relabels pipeline:ready -> pipeline:running.
# The guard hook (guard_auto_pipeline.py) then keeps the run on that branch and PR.
# Uses `gh api` (REST) only: `gh pr` needs GraphQL, which cloud sessions refuse with a 403.
# Usage: scripts/auto-pipeline-claim.sh <pr-number> (tests: scripts/auto-pipeline-claim.test.sh)
set -euo pipefail

pr="${1:-}"
[[ "$pr" =~ ^[0-9]+$ ]] || { echo "usage: $0 <pr-number>" >&2; exit 1; }

cd "$(git rev-parse --show-toplevel)"
claim="$(git rev-parse --git-dir)/auto-pipeline-claim"
if [ -e "$claim" ]; then
  echo "refused: this run already claimed a feature:" >&2
  cat "$claim" >&2
  exit 1
fi

info="$(gh api "repos/{owner}/{repo}/pulls/$pr" \
  --jq '[.state, .head.ref, ([.labels[].name] | index("pipeline:ready") != null)] | @tsv')"
IFS=$'\t' read -r state branch ready <<< "$info"
[ "$state" = "open" ] || { echo "refused: PR #$pr is $state" >&2; exit 1; }
[[ "$branch" == feat/* ]] || { echo "refused: PR #$pr is on $branch, not a feat/ branch" >&2; exit 1; }
[ "$ready" = "true" ] || { echo "refused: PR #$pr is not labelled pipeline:ready" >&2; exit 1; }

( set -o noclobber; printf 'pr=%s\nbranch=%s\nclaimed_at=%s\n' "$pr" "$branch" "$(date -u +%FT%TZ)" > "$claim" ) \
  || { echo "refused: claim file appeared concurrently" >&2; exit 1; }

git fetch origin --quiet
git checkout -B "$branch" "origin/$branch" --quiet
# PUT replaces all labels in one call, so the PR never carries two pipeline:* labels.
gh api -X PUT "repos/{owner}/{repo}/issues/$pr/labels" -f 'labels[]=pipeline:running' >/dev/null
echo "claimed PR #$pr on $branch"
