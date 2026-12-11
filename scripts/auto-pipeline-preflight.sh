#!/usr/bin/env bash
# Preflight for /auto-pipeline: exits non-zero unless the run can work.
# - GitHub API with push permission on this repo. Do not use `gh auth status` here: in cloud sessions GH_TOKEN is a
#   stand-in that Anthropic's proxy replaces with real credentials, so `gh auth status` reports "invalid" while API
#   calls succeed.
# - Docker, which the stages' done-when checks need (AGENTS.md, Cloud sessions).
# Also prints an existing claim, so the run can resume it instead of claiming another feature.
set -uo pipefail

cd "$(git rev-parse --show-toplevel)"
say() { echo "[preflight] $*"; }
fail=0

push="$(gh api 'repos/{owner}/{repo}' --jq .permissions.push 2>&1)"
if [ "$push" = "true" ]; then
  say "github: API reachable, push permission"
else
  say "FAIL github: no API access with push permission ($push)"
  fail=1
fi

if docker info >/dev/null 2>&1; then
  say "docker: available"
else
  say "FAIL docker: not available"
  fail=1
fi

claim="$(git rev-parse --git-dir)/auto-pipeline-claim"
if [ -e "$claim" ]; then
  say "claim: this run already claimed a feature; resume it"
  sed 's/^/[preflight]   /' "$claim"
fi

[ "$fail" -eq 0 ] && say "ok" || say "stop: fix the FAIL lines above"
exit "$fail"
