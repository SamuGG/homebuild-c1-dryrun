#!/usr/bin/env bash
# The whole measurement in one command: builds the deployed image, starts it with staging's limits and sends the mix.
#   perf/measure.sh                 the baseline: three 2-minute runs at the comparison rate (about 11 minutes)
#   perf/measure.sh knee 2 3 4 5    one minute at each rate, until p95 passes two seconds
# SKIP_BUILD=1 keeps the current image. Other settings (CPUS, MEMORY, docker options in API_ARGS) go to run-api.sh.
# Needs the AppHost's PostgreSQL, seeded (docs/performance.md). Leave the Mac alone while it runs.
set -euo pipefail
cd "$(dirname "$0")/.."
RATE=${RATE:-18}
SECONDS_EACH=${SECONDS_EACH:-120}
LABEL=${LABEL:-baseline}

# On battery macOS slows the CPU down, and the numbers can't be compared with any other run.
on_mains() { ! command -v pmset >/dev/null || pmset -g batt | grep -q "AC Power"; }
on_mains || { echo "The Mac is on battery: plug it in before measuring" >&2; exit 2; }

[ -n "${SKIP_BUILD:-}" ] || perf/build-api.sh
dotnet build -c Release tools/LoadRunner -v q --nologo >/dev/null
# shellcheck disable=SC2086 # API_ARGS is a list of options
perf/run-api.sh ${API_ARGS:-}
trap 'docker stop homebuild-perf-api >/dev/null; [ -z "${sampler:-}" ] || kill "$sampler" 2>/dev/null' EXIT

# A cold API needs its half CPU to compile code: its first minute costs about eight times as much per call. Sent the full
# rate it falls behind and never catches up, so stay at 2 pages/s until that's over, then climb in small steps: a jump from
# 8 to 18 pages/s was enough to queue requests, use up PostgreSQL's connections and end in the memory limit.
echo "warming up for 4 minutes"
for step in "2 90" "5 30" "8 30" "11 30" "14 30" "17 30"; do
  dotnet tools/LoadRunner/bin/Release/net11.0/LoadRunner.dll --rate "${step% *}" --seconds "${step#* }" --warmup 0 >/dev/null || true
done

run() { # name rate seconds warmup: one run, with the container's CPU and memory sampled during its measured part
  local stats code=0
  stats=$(mktemp)
  { sleep "$4"; while true; do docker stats --no-stream --format '{{.CPUPerc}} {{.MemUsage}}' homebuild-perf-api >> "$stats"; done; } 2>/dev/null &
  sampler=$!
  dotnet tools/LoadRunner/bin/Release/net11.0/LoadRunner.dll --rate "$2" --seconds "$3" --warmup "$4" --csv "perf/results/$1.csv" || code=$?
  kill "$sampler" 2>/dev/null; wait "$sampler" 2>/dev/null || true
  awk '{ sub("%", "", $1); cpu += $1; m = $2; sub("MiB", "", m); if (m + 0 > mem) mem = m + 0 } END { if (NR) printf "container: CPU %.0f%% on average, memory up to %.0f MiB\n", cpu / NR, mem }' "$stats"
  rm -f "$stats"
  if [ "$(docker inspect -f '{{.State.Running}}' homebuild-perf-api)" != true ]; then
    echo "The API stopped: $(docker inspect -f 'exit code {{.State.ExitCode}}, out of memory: {{.State.OOMKilled}}' homebuild-perf-api)" >&2
    exit 2
  fi
  on_mains || { echo "The Mac went on battery: this run doesn't count" >&2; exit 2; }
  return $code
}

failed=0
if [ "${1:-}" = knee ]; then
  shift
  out=$(mktemp)
  for rate in "$@"; do
    echo "== $rate pages/s"
    # A pipe runs `run` in a subshell, whose exit wouldn't stop this script: pass on its exit code 2 by hand.
    set +e; run "knee-$rate" "$rate" 60 5 | tee "$out"; code=${PIPESTATUS[0]}; set -e
    [ "$code" -ne 2 ] || exit 2
    p95=$(sed -nE 's/.*p95 ([0-9]+) ms, p99.*/\1/p' "$out")
    [ "${p95:-9999}" -lt 2000 ] || { echo "p95 passed two seconds: the knee is below $rate pages/s"; break; }
  done
else
  for n in 1 2 3; do
    echo "== $LABEL, run $n of 3, $RATE pages/s"
    run "$LABEL-$n" "$RATE" "$SECONDS_EACH" 5 || failed=1
  done
fi
exit $failed
