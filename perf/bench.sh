#!/usr/bin/env bash
# Runs the benchmarks in Release: perf/bench.sh, or some of them: perf/bench.sh --filter '*Cursor*'
# The units benchmarks read the AppHost's seeded PostgreSQL (docs/performance.md).
set -euo pipefail
cd "$(dirname "$0")/.."
Database__Password=$(dotnet aspire secret get Parameters:app-password 2>/dev/null | tail -1) || true
[ -n "$Database__Password" ] || { echo "No app-password in the AppHost's secrets" >&2; exit 1; }
export ConnectionStrings__HomeBuild="Host=localhost;Port=5432;Database=homebuild;Username=homebuild_app;Password=$Database__Password"
[ $# -gt 0 ] || set -- --filter '*'
exec dotnet run -c Release --project perf/HomeBuild.Benchmarks -- "$@"
