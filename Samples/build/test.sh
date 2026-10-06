#!/usr/bin/env bash
# Builds and tests the samples in the SDK container. The parent folder is mounted so ../../Nugets resolves; the Docker
# socket lets Testcontainers start PostgreSQL next to the container.
# Usage: bash Samples/build/test.sh [test filter]
set -uo pipefail
FILTER=""; [ -n "${1:-}" ] && FILTER="--filter \"$1\""
MSYS_NO_PATHCONV=1 docker run --rm \
  -v //var/run/docker.sock:/var/run/docker.sock -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal \
  --add-host=host.docker.internal:host-gateway \
  -v "C:/Users/Kamersoft/Software:/work" -v xnet-art-samples:/artifacts -w /work/Xpandables.Net/Samples \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet test Social.slnx -c Release --artifacts-path /artifacts $FILTER > /work/Xpandables.Net/Samples/.test.log 2>&1; rc=\$?
grep -E 'error [A-Z]+[0-9]+|warning [A-Z]+[0-9]+|\[FAIL\]|Passed!|Failed!' /work/Xpandables.Net/Samples/.test.log | sort -u | tail -40
exit \$rc"
