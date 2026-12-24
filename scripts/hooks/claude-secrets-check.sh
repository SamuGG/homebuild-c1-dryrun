#!/usr/bin/env bash
# Claude Code PreToolUse hook (Bash): runs the secret checks before `git commit` or `git push`.
# Exit 2 blocks the command and sends the findings back to Claude.
set -uo pipefail
cmd=$(jq -r '.tool_input.command // ""')
[[ "$cmd" =~ (^|[[:space:];&|])git[[:space:]]+(commit|push) ]] || exit 0
if [[ "$cmd" == *--no-verify* || ( "$cmd" =~ git[[:space:]]+commit && "$cmd" =~ [[:space:]]-[a-zA-Z]*n ) ]]; then
  echo "Skipping the secret checks isn't allowed. Fix the findings instead." >&2; exit 2
fi
cd "$(git rev-parse --show-toplevel)"
scripts/hooks/scan-secrets.sh && scripts/scan-staged.sh || exit 2
