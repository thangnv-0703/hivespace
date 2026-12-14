#!/usr/bin/env bash
# Tests for auto-pipeline-claim.sh, with a throwaway repo and a fake `gh` that, like a cloud session, refuses
# everything except REST calls (`gh api`). Run: bash scripts/auto-pipeline-claim.test.sh
set -uo pipefail

dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
fails=0
fail() { echo "FAIL [$CASE] $*"; fails=$((fails + 1)); }

# FAKE_PR is what the PR lookup returns: state, branch, has pipeline:ready (tab-separated).
mkdir "$tmp/bin"
cat > "$tmp/bin/gh" <<'GH'
#!/usr/bin/env bash
if [ "$1" != "api" ] || [ "${2:-}" = "graphql" ]; then
  echo "HTTP 403: GitHub GraphQL is not available from Claude Code sessions" >&2
  exit 1
fi
echo "$*" >> "$GH_LOG"
case "$*" in
  *"-X PUT"*) exit "${FAKE_PUT_EXIT:-0}" ;;
  *) printf '%b\n' "$FAKE_PR" ;;
esac
GH
chmod +x "$tmp/bin/gh"
export PATH="$tmp/bin:$PATH" GH_LOG="$tmp/gh.log"

setup() { # case-name: a fresh clone on main, with feat/020-orders on origin
  CASE="$1"
  rm -rf "$tmp/origin" "$tmp/repo"; : > "$GH_LOG"
  export FAKE_PR='open\tfeat/020-orders\ttrue' FAKE_PUT_EXIT=0
  git init -q -b main "$tmp/origin"
  git -C "$tmp/origin" -c user.name=t -c user.email=t@example.com commit -q --allow-empty -m init
  git -C "$tmp/origin" branch feat/020-orders
  git clone -q "$tmp/origin" "$tmp/repo"
}
claim() { out="$(cd "$tmp/repo" && bash "$dir/auto-pipeline-claim.sh" "$@" 2>&1)"; code=$?; }
refused() { # expected text: refuses without claiming, switching branch or changing a label
  [ "$code" -ne 0 ] || fail "expected a refusal, got exit 0"
  [[ "$out" == *"$1"* ]] || fail "expected '$1' in: $out"
  [ ! -e "$tmp/repo/.git/auto-pipeline-claim" ] || fail "claim file written"
  [ "$(git -C "$tmp/repo" branch --show-current)" = main ] || fail "branch switched"
  ! grep -q -- '-X PUT' "$GH_LOG" || fail "label changed"
}

setup "claims a ready PR"
claim 7
[ "$code" -eq 0 ] || fail "exit $code: $out"
grep -qx 'pr=7' "$tmp/repo/.git/auto-pipeline-claim" 2>/dev/null || fail "claim file has no pr=7"
grep -qx 'branch=feat/020-orders' "$tmp/repo/.git/auto-pipeline-claim" 2>/dev/null || fail "claim file has no branch"
[ "$(git -C "$tmp/repo" branch --show-current)" = feat/020-orders ] || fail "not on the feature branch"
grep -q -- '-X PUT .*/issues/7/labels .*labels\[\]=pipeline:running' "$GH_LOG" || fail "label not set to pipeline:running"

setup "refuses a second claim"
claim 7
claim 8
[ "$code" -ne 0 ] || fail "second claim accepted"
[[ "$out" == *"already claimed"* ]] || fail "unexpected output: $out"
! grep -q '/8' "$GH_LOG" || fail "touched PR 8"

setup "refuses a closed PR"
FAKE_PR='closed\tfeat/020-orders\ttrue'
claim 7; refused "is closed"

setup "refuses a branch that is not feat/"
FAKE_PR='open\tfix/x\ttrue'
claim 7; refused "not a feat/ branch"

setup "refuses a PR without pipeline:ready"
FAKE_PR='open\tfeat/020-orders\tfalse'
claim 7; refused "not labelled pipeline:ready"

setup "refuses a bad PR number"
claim abc; refused "usage:"

setup "fails when the label cannot be set"
FAKE_PUT_EXIT=1
claim 7
[ "$code" -ne 0 ] || fail "reported success"
[[ "$out" != *"claimed PR"* ]] || fail "printed a successful claim"

if [ "$fails" -eq 0 ]; then echo "auto-pipeline-claim: all tests passed"; else echo "auto-pipeline-claim: $fails failed"; exit 1; fi
