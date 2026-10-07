#!/usr/bin/env bash
# Builds and tests the samples in the SDK container. The packages folder is mounted where ../../Nugets resolves from
# Samples/; the Docker socket lets Testcontainers start PostgreSQL next to the container.
# Usage: bash Samples/build/test.sh [test filter]
set -uo pipefail
source "$(dirname "$0")/env.sh"
FILTER=""; [ -n "${1:-}" ] && FILTER="--filter \"$1\""
docker run --rm \
  -v //var/run/docker.sock:/var/run/docker.sock -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal \
  --add-host=host.docker.internal:host-gateway \
  -v "$REPO_HOST:/work/repo" -v "$NUGETS_HOST:/work/Nugets" -v xnet-art-samples:/artifacts -w /work/repo/Samples \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet test Social.slnx -c Release --artifacts-path /artifacts $FILTER > .test.log 2>&1; rc=\$?
grep -E 'error [A-Z]+[0-9]+|warning [A-Z]+[0-9]+|\[FAIL\]|Passed!|Failed!' .test.log | sort -u | tail -40
exit \$rc"
