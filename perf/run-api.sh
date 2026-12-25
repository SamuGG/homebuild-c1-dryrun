#!/usr/bin/env bash
# Starts the image we deploy, with staging's limits, against the AppHost's seeded database.
# Usage: perf/run-api.sh [docker run options…]    CPUS=2 MEMORY=768m perf/run-api.sh -e DOTNET_gcServer=0
#        CPUS= MEMORY= perf/run-api.sh            no limits
#        TOOLS=1 perf/run-api.sh                  shares /tmp with perf/tools.sh
# Build the image first: perf/build-api.sh. The API listens on http://localhost:5090 (PORT).
set -euo pipefail
cd "$(dirname "$0")/.."
name=homebuild-perf-api
limits=()
[ -n "${CPUS=0.5}" ] && limits+=(--cpus "$CPUS")
# The same value for both: with --memory alone Docker lets the container use as much swap again.
[ -n "${MEMORY=768m}" ] && limits+=(--memory "$MEMORY" --memory-swap "$MEMORY")
[ -n "${TOOLS:-}" ] && limits+=(-v homebuild-perf-tmp:/tmp)

# homebuild_app's password goes from the AppHost's secret store to the API through this script's environment. `-e NAME`
# without a value keeps it off the command line, so neither `ps` nor this script's output shows it.
Database__Password=$(dotnet aspire secret get Parameters:app-password 2>/dev/null | tail -1) || true
[ -n "$Database__Password" ] || { echo "No app-password in the AppHost's secrets" >&2; exit 1; }
export Database__Password

docker rm -f "$name" >/dev/null 2>&1 || true
# host.docker.internal is this Mac, seen from a container. The CI environment reads no settings from AWS.
docker run -d --name "$name" -p "${PORT:-5090}:8080" ${limits[@]+"${limits[@]}"} \
  -e ASPNETCORE_ENVIRONMENT=CI \
  -e ConnectionStrings__HomeBuild="Host=host.docker.internal;Port=5432;Database=homebuild;Username=homebuild_app" \
  -e Database__Password \
  -e Messaging__RelayEnabled=false \
  "$@" "${IMAGE:-homebuild-api:latest}" >/dev/null
for _ in $(seq 60); do
  curl -sf -o /dev/null -m 1 "http://localhost:${PORT:-5090}/ready" && { echo "$name is ready on port ${PORT:-5090} (cpus ${CPUS:-all}, memory ${MEMORY:-all})"; exit 0; }
  sleep 0.5
done
echo "$name isn't ready after 30 s; its last lines:" >&2
docker logs --tail 5 "$name" >&2
exit 1
