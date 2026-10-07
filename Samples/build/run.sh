#!/usr/bin/env bash
# Runs the load test in compose: db, the AOT API, the load client. STEPS, API_PORT and
# XPANDABLES_NUGETS can be set. docker stats of the API are sampled every 2 s; the API's peak CPU and memory of each
# step (from the STEP lines the load client prints) are appended to the report.
# Usage: STEPS=100 bash Samples/build/run.sh
set -uo pipefail
source "$(dirname "$0")/env.sh"
cd "$REPO/Samples"
export XPANDABLES_NUGETS="$NUGETS_HOST"
mkdir -p reports
stamp=$(date -u +%Y%m%d-%H%M)
stats="reports/$stamp-stats.csv"
console="reports/.console.log"
docker compose up -d --build db api
docker compose --profile load build loadtest
touch "$stats" reports/.start
( while [ ! -f reports/.stop ]; do
    line=$(docker stats --no-stream --format '{{.CPUPerc}},{{.MemUsage}}' social-api-1 2>/dev/null)
    [ -n "$line" ] && echo "$(date -u +%s),$line" >> "$stats"
    sleep 2
  done ) &
sampler=$!
docker compose --profile load run --rm --no-deps loadtest | tee "$console"; rc=${PIPESTATUS[0]}
touch reports/.stop; wait $sampler; rm -f reports/.stop
docker compose --profile load down -v
report=$(find reports -name '*.md' -newer reports/.start | head -1)
if [ -n "$report" ]; then
  { printf '\n## API resources per step\n\n| Users | Peak CPU (%% of one core) | Peak memory |\n|---:|---:|---:|\n'
    grep '^STEP ' "$console" | while read -r _ users from to; do
      awk -F, -v from="$from" -v to="$to" -v users="$users" '
        $1 >= from && $1 <= to { gsub("%", "", $2); split($3, m, " "); v = m[1] + 0; if (m[1] ~ /GiB/) v *= 1024;
          if ($2 + 0 > cpu) cpu = $2 + 0; if (v > mem) mem = v }
        END { printf "| %s | %.0f %% | %.0f MiB |\n", users, cpu, mem }' "$stats"
    done
    printf '\nSampled every 2 s.\n'; } >> "$report"
fi
rm -f "$console" reports/.start
echo "exit=$rc"
exit $rc
