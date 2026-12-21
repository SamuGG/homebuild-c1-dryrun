#!/usr/bin/env bash
# Stop hook: before Claude Code finishes, the solution builds and the fast tests pass (the in-process projects;
# the Docker-backed API and Workers tests and the end-to-end journeys are left to CI).
# Exit 2 sends the output back to Claude Code, which fixes the problem and tries to stop again.
set -uo pipefail
cd "${CLAUDE_PROJECT_DIR:-$(dirname "$0")/../..}" || exit 0
# Nothing to check when no source file changed since the last commit.
git diff --quiet HEAD -- '*.cs' '*.csproj' '*.props' '*.razor' '*.json' 2>/dev/null \
  && [ -z "$(git ls-files --others --exclude-standard -- '*.cs' '*.csproj' '*.razor')" ] && exit 0
fail() { { echo "$1"; printf '%s\n' "$2" | grep -E 'error|failed|Failed' | head -30; } >&2; exit 2; }
out=$(dotnet build -v q 2>&1) || fail "dotnet build failed:" "$out"
for p in Architecture Domain Infra Notifications Payments Web.Components Web; do
  out=$(dotnet test --project "tests/HomeBuild.$p.Tests" --no-build 2>&1) || fail "HomeBuild.$p.Tests failed:" "$out"
done
exit 0
