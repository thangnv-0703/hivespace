#!/usr/bin/env bash
# Tests for guard_auto_pipeline.py. Run: bash scripts/guard-auto-pipeline.test.sh
set -uo pipefail

dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
py="$(command -v python3 || command -v python)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
fails=0

run() { # expected-exit tool json-input
  local expected="$1" tool="$2" input="$3" got
  printf '{"tool_name":"%s","tool_input":%s}' "$tool" "$input" | "$py" "$dir/guard_auto_pipeline.py" 2>/dev/null
  got=$?
  if [ "$got" != "$expected" ]; then
    echo "FAIL (want $expected, got $got) [$MODE] $tool $input"
    fails=$((fails + 1))
  fi
}
bash_cmd() { run "$1" Bash "$("$py" -c 'import json,sys; print(json.dumps({"command": sys.argv[1]}))' "$2")"; }

export AUTO_PIPELINE_CURRENT_BRANCH=feat/020-orders

# ---- no claim: always-on rules ----
MODE=no-claim
export AUTO_PIPELINE_CLAIM_FILE="$tmp/none"
bash_cmd 0 'git status'
bash_cmd 0 'git push'
bash_cmd 0 'git push -u origin feat/020-orders'
bash_cmd 0 'git checkout -B feat/021-x origin/feat/021-x'
bash_cmd 0 'gh pr edit 7 --add-label pipeline:ready --remove-label pipeline:draft'
bash_cmd 0 'gh pr edit 7 --add-label pipeline:done --remove-label pipeline:running'
bash_cmd 2 'gh pr merge 7 --squash'
bash_cmd 2 'gh pr merge --auto 7'
bash_cmd 2 'cd x && gh pr merge 7'
bash_cmd 2 'gh api -X PUT repos/o/r/pulls/7/merge'
bash_cmd 2 "gh api graphql -f query='mutation { enablePullRequestAutoMerge(input:{}) { clientMutationId } }'"
bash_cmd 2 'git push --force'
bash_cmd 2 'git push -f origin feat/020-orders'
bash_cmd 2 'git push -uf origin feat/020-orders'
bash_cmd 2 'git push --force-with-lease'
bash_cmd 2 'git push origin +feat/020-orders'
bash_cmd 2 'git push origin :feat/020-orders'
bash_cmd 2 'git push origin --delete feat/020-orders'
bash_cmd 2 'git push origin main'
bash_cmd 2 'git push origin HEAD:main'
bash_cmd 2 'git -C /repo push --force'
bash_cmd 2 'rtk git push --force'
bash_cmd 2 'bash -c "git push --force"'
bash_cmd 2 'gh pr edit 7 --add-label pipeline:running'
bash_cmd 2 'gh pr edit 7 --add-label=pipeline:running'
run 2 mcp__github__merge_pull_request '{"pullNumber":7}'
run 0 mcp__github__create_pull_request '{}'
# redirections are not arguments, and do not hide the arguments around them
bash_cmd 0 'git push 2>&1 | tail -3'
bash_cmd 2 'git push --force 2>&1 | tail -3'
bash_cmd 2 'git push 2>&1 --force'
bash_cmd 2 'git push origin main 2>/dev/null'
bash_cmd 2 'git push >/tmp/out.log origin main'
bash_cmd 2 'git push origin HEAD:main &> /tmp/out.log'
bash_cmd 2 'echo hi > /tmp/a && git push --force'
bash_cmd 2 'echo hi 2>&1; git push --force'
bash_cmd 2 'git commit -m "a > b" && git push --force'
bash_cmd 2 'cat <(git push --force)'
bash_cmd 2 'bash -c "git push --force 2>&1"'
bash_cmd 2 'gh pr merge 7 2>&1'

# ---- claimed: PR 7 on feat/020-orders ----
MODE=claimed
export AUTO_PIPELINE_CLAIM_FILE="$tmp/claim"
printf 'pr=7\nbranch=feat/020-orders\n' > "$AUTO_PIPELINE_CLAIM_FILE"
bash_cmd 0 'git push'
bash_cmd 0 'git push origin feat/020-orders'
bash_cmd 0 'git push origin HEAD'
bash_cmd 0 'git push 2>&1 | tail -3'
bash_cmd 0 'git push origin feat/020-orders 2>&1 | tail -2'
bash_cmd 0 'git push -q 2>/dev/null'
bash_cmd 0 'git push > /tmp/out.log 2>&1'
bash_cmd 0 'git push &> "/tmp/my out.log"'
bash_cmd 0 'git add -A && git commit -qm "T1: a -> b" && git push 2>&1 | tail -1'
bash_cmd 0 'git checkout feat/020-orders 2>&1'
bash_cmd 0 'gh pr comment 7 --body-file /tmp/b.md 2>&1'
bash_cmd 0 'git checkout feat/020-orders'
bash_cmd 0 'git checkout -- web/app.ts'
bash_cmd 0 'git checkout .'
bash_cmd 0 'git branch --show-current'
bash_cmd 0 'git commit -m "FEAT-020 T1: x"'
bash_cmd 0 'gh pr ready 7'
bash_cmd 0 'gh pr comment 7 --body-file /tmp/b.md'
bash_cmd 0 'gh pr edit 7 --add-label pipeline:done --remove-label pipeline:running'
bash_cmd 0 'gh pr edit https://github.com/o/r/pull/7 --body-file b.md'
bash_cmd 0 'gh pr comment --body x'
bash_cmd 0 "gh api -X PATCH 'repos/{owner}/{repo}/pulls/7' -f title='feat(x): y' -F body=@/tmp/b.md"
bash_cmd 0 "gh api -X POST 'repos/{owner}/{repo}/pulls/7/ccr/ready_for_review'"
bash_cmd 0 "gh api -X PUT 'repos/{owner}/{repo}/issues/7/labels' -f 'labels[]=pipeline:done'"
bash_cmd 0 "gh api -X PUT 'repos/{owner}/{repo}/issues/7/labels' -f 'labels[]=pipeline:blocked'"
bash_cmd 0 "gh api -X POST 'repos/{owner}/{repo}/issues/7/comments' -F body=@/tmp/b.md"
bash_cmd 0 'bash scripts/auto-pipeline-claim.sh 9'
bash_cmd 2 'git push origin feat/021-other'
bash_cmd 2 'git push origin feat/021-other 2>&1 | tail -2'
bash_cmd 2 'git checkout feat/021-other 2>/dev/null'
bash_cmd 2 'gh pr comment 8 --body x 2>&1'
bash_cmd 2 'git checkout feat/021-other'
bash_cmd 2 'git switch -c feat/099-new'
bash_cmd 2 'git checkout main'
bash_cmd 2 'git branch -D feat/021-other'
bash_cmd 2 'git worktree add ../x feat/021-other'
bash_cmd 2 'git reset --hard origin/main'
bash_cmd 2 'gh pr edit 8 --add-label pipeline:done'
bash_cmd 2 'gh pr comment 8 --body x'
bash_cmd 2 'gh pr ready 8'
bash_cmd 2 'gh pr checkout 8'
bash_cmd 2 'gh api repos/o/r/issues/8/labels -f labels[]=pipeline:done'
bash_cmd 2 "gh api -X PATCH 'repos/{owner}/{repo}/pulls/8' -F body=@/tmp/b.md"
bash_cmd 2 "gh api -X POST 'repos/{owner}/{repo}/pulls/8/ccr/ready_for_review'"
bash_cmd 2 "gh api -X PUT 'repos/{owner}/{repo}/issues/8/labels' -f 'labels[]=pipeline:done'"
bash_cmd 2 "gh api -X POST 'repos/{owner}/{repo}/issues/8/comments' -F body=@/tmp/b.md"
bash_cmd 2 "gh api -X PUT 'repos/{owner}/{repo}/issues/7/labels' -f 'labels[]=pipeline:running'"
bash_cmd 2 "gh api -X PUT 'repos/{owner}/{repo}/pulls/7/ccr/auto_merge'"
bash_cmd 2 'rm .git/auto-pipeline-claim'
bash_cmd 2 "sed -i 's/x/y/' scripts/guard_auto_pipeline.py"
run 2 Write '{"file_path":"/repo/.git/auto-pipeline-claim","content":""}'
run 2 Edit '{"file_path":"/repo/scripts/guard_auto_pipeline.py"}'
run 2 Edit '{"file_path":"/repo/.claude/settings.json"}'
run 0 Edit '{"file_path":"/repo/services/catalog/x.cs"}'
export AUTO_PIPELINE_CURRENT_BRANCH=feat/021-other
bash_cmd 2 'gh pr comment --body x'
bash_cmd 2 'git push'

if [ "$fails" -eq 0 ]; then echo "guard-auto-pipeline: all tests passed"; else echo "guard-auto-pipeline: $fails failed"; exit 1; fi
