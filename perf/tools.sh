#!/usr/bin/env bash
# Runs a diagnostic tool against the API's container: TOOLS=1 perf/run-api.sh, then for example
#   perf/tools.sh dotnet-counters collect -p 1 --counters System.Runtime --duration 00:02:00 --format csv -o /results/gc.csv
# Results go to perf/results. The runtime's diagnostic socket is a file in /tmp, so the tools need the API's /tmp (a shared
# volume), its processes (to see process 1) and its user (the socket belongs to that user).
set -euo pipefail
cd "$(dirname "$0")"
docker image inspect homebuild-perf-tools >/dev/null 2>&1 || docker build -q -t homebuild-perf-tools -f tools.Dockerfile . >/dev/null
mkdir -p results
tty=(); [ -t 1 ] && tty=(-it)
exec docker run --rm ${tty[@]+"${tty[@]}"} --pid container:homebuild-perf-api --user "$(docker inspect -f '{{.Config.User}}' homebuild-perf-api)" \
  -v homebuild-perf-tmp:/tmp -v "$PWD/results:/results" homebuild-perf-tools "$@"
