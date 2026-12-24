#!/usr/bin/env bash
# Claude Code PreToolUse hook (Bash): runs the secret checks before `git commit` or `git push`.
# Exit 2 blocks the command and sends the findings back to Claude.
set -uo pipefail
cmd=$(jq -r '.tool_input.command // ""')
# Options may stand between git and its subcommand (git -C <folder> commit), so match up to the next ; & or |.
git='(^|[[:space:];&|(/])git[[:space:]]([^;&|]*[[:space:]])?'
[[ "$cmd" =~ ${git}(commit|push)([[:space:]]|$) ]] || exit 0
# Git accepts --no-verify shortened to --no-veri; -n means it for commit only (for push it's a dry run).
skip='commit[[:space:]]([^;&|]*[[:space:]])?-[aeiopqsvz]*n[a-zA-Z]*([[:space:]]|$)'
if [[ "$cmd" == *--no-veri* || "$cmd" =~ ${git}${skip} ]]; then
  echo "Skipping the secret checks isn't allowed. Fix the findings instead." >&2; exit 2
fi
cd "$(git rev-parse --show-toplevel)"
scripts/hooks/scan-secrets.sh && scripts/scan-staged.sh || exit 2
