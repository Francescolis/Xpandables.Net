#!/usr/bin/env bash
# Publishes Social.Api and Marketplace.Api Native AOT (linux-x64) from the local packages and fails on any trim (IL2xxx), AOT (IL3xxx),
# generator (X??nnn) or request delegate generator (RDGnnn) warning.
set -uo pipefail
source "$(dirname "$0")/env.sh"
docker run --rm \
  -v "$REPO_HOST:/work/repo" -v "$NUGETS_HOST:/work/Nugets" -v xnet-art-samples-aot:/artifacts -w /work/repo/Samples \
  mcr.microsoft.com/dotnet/sdk:11.0 bash -c "
apt-get update -qq >/dev/null && apt-get install -y -qq clang zlib1g-dev >/dev/null 2>&1 || exit 2
dotnet publish Social.Api/Social.Api.csproj -r linux-x64 -c Release -p:TreatWarningsAsErrors=false --artifacts-path /artifacts > .aot.log 2>&1; rc=\$?
dotnet publish Marketplace.Api/Marketplace.Api.csproj -r linux-x64 -c Release -p:TreatWarningsAsErrors=false --artifacts-path /artifacts >> .aot.log 2>&1 || rc=1
grep -E 'warning (IL[23][0-9]{3}|X[A-Z]{2}[0-9]{3}|RDG[0-9]{3})' .aot.log | sed 's/ \[.*//' | sort -u > .aot-warnings.log
cat .aot-warnings.log; ls -la /artifacts/publish/Social.Api/release_linux-x64/Social.Api
[ \$rc -eq 0 ] && [ ! -s .aot-warnings.log ]"
