#!/usr/bin/env bash
# Runs the load test in compose: db, the AOT API, the load client. STEPS, PASSWORD_ITERATIONS and API_PORT can be set.
# docker stats of the API are sampled into reports/<time>-stats.csv while the test runs; their peaks are appended to
# the report.
# Usage: STEPS=100 bash Samples/build/run.sh
set -uo pipefail
cd "$(dirname "$0")/.."
mkdir -p reports
stamp=$(date -u +%Y%m%d-%H%M)
stats="reports/$stamp-stats.csv"
docker compose up -d --build db api
docker compose --profile load build loadtest
( while [ ! -f reports/.stop ]; do
    docker stats --no-stream --format '{{.Name}},{{.CPUPerc}},{{.MemUsage}}' social-api-1 >> "$stats" 2>/dev/null
    sleep 2
  done ) &
sampler=$!
docker compose --profile load run --rm --no-deps loadtest; rc=$?
touch reports/.stop; wait $sampler; rm -f reports/.stop
docker compose --profile load down
report=$(ls -t reports/*.md 2>/dev/null | head -1)
if [ -n "$report" ] && [ -s "$stats" ]; then
  awk -F, '{ gsub("%","",$2); split($3, m, " "); v=m[1]+0; if (m[1] ~ /GiB/) v*=1024; if ($2+0 > cpu) cpu=$2+0; if (v > mem) mem=v }
    END { printf "\n## API resources\n\nPeak CPU %.0f %% (of one core), peak memory %.0f MiB, sampled every 2 s.\n", cpu, mem }' "$stats" >> "$report"
fi
echo "exit=$rc"
exit $rc
