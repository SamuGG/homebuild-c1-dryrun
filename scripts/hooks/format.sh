#!/usr/bin/env bash
# PostToolUse hook (Edit|Write): the edited C# file must pass the same whitespace check as CI.
# Exit 2 sends the output back to Claude Code, which fixes the file before going on.
set -uo pipefail
file=$(python3 -c 'import json,sys; print(json.load(sys.stdin).get("tool_input", {}).get("file_path", ""))' 2>/dev/null)
case "$file" in *.cs) ;; *) exit 0 ;; esac
case "$file" in */obj/*|*/bin/*|*/Migrations/*) exit 0 ;; esac
cd "${CLAUDE_PROJECT_DIR:-$(dirname "$0")/../..}" || exit 0
[ -f "$file" ] || exit 0
if ! out=$(dotnet format whitespace --folder --verify-no-changes --include "$file" 2>&1); then
  {
    echo "dotnet format whitespace: $file isn't formatted as .editorconfig says."
    printf '%s\n' "$out" | tail -20
    echo "Fix it with: dotnet format whitespace --folder --include $file"
  } >&2
  exit 2
fi
