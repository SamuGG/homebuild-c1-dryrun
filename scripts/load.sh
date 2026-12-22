#!/usr/bin/env bash
# A small, steady load on a deployed environment, to count what a deployment breaks.
# Each round: list developments, list a development's units, get a unit (v1), then one write: an admin edits that
# unit with its current price and description (v2 PUT, so nothing changes but the rows are written).
# Prints a line every 30 s and, at the end, the totals: requests, non-2xx responses by status, and latency.
# Usage: scripts/load.sh <api-url> <admin-token-file> [seconds]   (stop early with Ctrl-C: the totals still print)
set -uo pipefail
API=${1:?usage: scripts/load.sh <api-url> <admin-token-file> [seconds]}
TOKEN=$(cat "${2:?usage: scripts/load.sh <api-url> <admin-token-file> [seconds]}")
SECONDS_TO_RUN=${3:-1800}
DEV=0199a4f0-0000-7000-8000-000000000001
# Written every round, so no staging test may reserve it: each write changes sales.units' xmin, the concurrency token a
# reservation saves against, and a reservation in flight would fail as "unavailable". Bruno and the journeys use 1-3.
UNIT=0199a4f0-0000-7000-8001-000000000006
log=$(mktemp)
trap 'summary; rm -f "$log"; exit' INT TERM

call() { # method url [body]
  local out
  out=$(curl -s -o /dev/null -w "%{http_code} %{time_total}" -X "$1" "$2" -H "Authorization: Bearer $TOKEN" \
    ${3:+-H "Content-Type: application/json" --data "$3"} --max-time 10) || out="000 10"
  echo "$(date +%T) $1 ${2#"$API"} $out" >> "$log"
}

summary() {
  awk '{ n++; t[$3]++; s+=$5; if ($4 !~ /^2/) { e++; bad[$4]++; if (!first) first=$1; last=$1 } }
    END { printf "requests %d, non-2xx %d", n, e; for (c in bad) printf ", %s x%d", c, bad[c];
          if (e) printf " (first %s, last %s)", first, last; printf ", mean %.0f ms\n", n ? s/n*1000 : 0 }' "$log"
  awk '$4 !~ /^2/' "$log" | head -20
}

body=$(curl -s "$API/v1/units/$UNIT" -H "Authorization: Bearer $TOKEN")
# The write sends this price back unchanged; without it every PUT would be a 400 that hides the errors that matter.
price=$(echo "$body" | python3 -c "import sys,json; print(json.load(sys.stdin)['price'])" 2>/dev/null) \
  || { echo "Can't read unit $UNIT's price, so the write can't run: $(echo "$body" | head -c 200)" >&2; exit 1; }
description="Load loop $(date +%F)"
end=$((SECONDS + SECONDS_TO_RUN)); next=$((SECONDS + 30))
while [ $SECONDS -lt $end ]; do
  call GET "$API/v1/developments?pageSize=5"
  call GET "$API/v1/developments/$DEV/units"
  call GET "$API/v1/units/$UNIT"
  call PUT "$API/v2/units/$UNIT" "{\"price\": $price, \"description\": \"$description\"}"
  if [ $SECONDS -ge $next ]; then echo "$(date +%T) $(summary | head -1)"; next=$((SECONDS + 30)); fi
done
summary
rm -f "$log"
