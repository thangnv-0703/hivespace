#!/usr/bin/env bash
# PreToolUse hook: enforces the auto-pipeline "never" rules in cloud sessions (no merge or auto-merge, no force-push,
# and during a claimed run: no other branch, no other PR, no second feature). Logic lives in guard_auto_pipeline.py.
# Exit 2 blocks the call and shows stderr to the agent. Does nothing on local machines.
set -uo pipefail

[ "${CLAUDE_CODE_REMOTE:-}" = "true" ] || exit 0

dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
py="$(command -v python3 || command -v python || true)"
if [ -z "$py" ]; then
  echo "Blocked: guard-auto-pipeline needs python3 to check this call." >&2
  exit 2
fi
exec "$py" "$dir/guard_auto_pipeline.py"
