#!/usr/bin/env bash
# Runs the load test in compose: db, the AOT API, the load client. STEPS, PASSWORD_ITERATIONS and API_PORT can be set.
# docker stats of the API stream into reports/<time>-stats.csv while the test runs.
# Usage: STEPS=100 bash Samples/build/run.sh
set -uo pipefail
cd "$(dirname "$0")/.."
mkdir -p reports
stamp=$(date -u +%Y%m%d-%H%M)
docker compose up -d --build db api
docker stats --format '{{.Name}},{{.CPUPerc}},{{.MemUsage}}' "$(docker compose ps -q api)" > "reports/$stamp-stats.csv" &
sampler=$!
docker compose --profile load run --rm --build loadtest; rc=$?
kill $sampler 2>/dev/null
docker compose --profile load down
echo "exit=$rc"
exit $rc
