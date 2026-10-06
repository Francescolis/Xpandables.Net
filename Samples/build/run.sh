#!/usr/bin/env bash
# Runs the load test in compose: db, the AOT API, the load client. STEPS, PASSWORD_ITERATIONS and API_PORT can be set.
# docker stats of the API are sampled every 5 seconds into reports/<time>-stats.csv.
# Usage: STEPS=100 bash Samples/build/run.sh
set -uo pipefail
cd "$(dirname "$0")/.."
mkdir -p reports
stamp=$(date -u +%Y%m%d-%H%M)
docker compose up -d --build db api
api=$(docker compose ps -q api)
( while [ -n "$(docker ps -q --filter id="$api")" ]; do
    docker stats --no-stream --format '{{.Name}},{{.CPUPerc}},{{.MemUsage}}' "$api" >> "reports/$stamp-stats.csv"
    sleep 5
  done ) &
sampler=$!
docker compose --profile load run --rm --build loadtest; rc=$?
docker compose --profile load down
kill $sampler 2>/dev/null
echo "exit=$rc"
exit $rc
