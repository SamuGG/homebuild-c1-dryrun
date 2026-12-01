#!/usr/bin/env bash
# C6 Lab 1: where the test time goes. One `dotnet test --project` call per test project (Microsoft Testing Platform takes
# one project per call), ANSI colours stripped, then a Markdown table of project, tests and seconds.
# With GITHUB_STEP_SUMMARY set (CI), the table is also appended to the job summary. Exits non-zero if any project fails.
set -uo pipefail
cd "$(dirname "$0")/.."
CONFIG=${CONFIGURATION:-Debug}
EXTRA=("$@") # e.g. --no-build
status=0
failures=""
table="| Project | Tests | Passed | Skipped | Seconds |\n| --- | --- | --- | --- | --- |\n"
for project in tests/*Tests/*.csproj; do
  name=$(basename "$project" .csproj)
  start=$(date +%s.%N 2>/dev/null || python3 -c 'import time;print(time.time())')
  out=$(dotnet test --project "$project" -c "$CONFIG" "${EXTRA[@]}" 2>&1 | sed -E $'s/\x1b\\[[0-9;]*[A-Za-z]//g') || status=1
  end=$(date +%s.%N 2>/dev/null || python3 -c 'import time;print(time.time())')
  total=$(grep -E '^\s*total:' <<<"$out" | tail -1 | grep -oE '[0-9]+')
  passed=$(grep -E '^\s*succeeded:' <<<"$out" | tail -1 | grep -oE '[0-9]+')
  skipped=$(grep -E '^\s*skipped:' <<<"$out" | tail -1 | grep -oE '[0-9]+')
  seconds=$(python3 -c "print(f'{$end - $start:.1f}')")
  table+="| $name | ${total:-?} | ${passed:-?} | ${skipped:-?} | $seconds |\n"
  # Name the failures, so a red CI run says which test and why without opening the full log.
  if grep -qE '^failed ' <<<"$out"; then
    failures+="$(grep -E -A3 '^failed ' <<<"$out" | grep -vE '^\s+from ')\n"
  fi
done
[[ -n "${HOMEBUILD_TEST_SEED:-}" ]] && table+="\nTest order seed: ${HOMEBUILD_TEST_SEED} (replay with HOMEBUILD_TEST_SEED=${HOMEBUILD_TEST_SEED})\n"
printf "%b" "$table"
[[ -n "$failures" ]] && printf "\nFailures:\n%b" "$failures"
[[ -n "${GITHUB_STEP_SUMMARY:-}" ]] && printf "### Test time per project\n\n%b" "$table" >> "$GITHUB_STEP_SUMMARY"
exit $status
