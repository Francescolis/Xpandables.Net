#!/usr/bin/env bash
# Re-packs every Xpandables library (Release) into the local package folder and clears the samples' package folder, so
# the samples restore the bits just packed (the version stays 11.0.1).
set -euo pipefail
source "$(dirname "$0")/env.sh"
docker run --rm -v "$REPO_HOST:/src" -v "$NUGETS_HOST:/nugets" \
  -v xnet-nuget:/root/.nuget/packages -v xnet-art-pack:/artifacts -w /src mcr.microsoft.com/dotnet/sdk:11.0 \
  dotnet pack Xpandables.Net.slnx -c Release -o /nugets -p:GeneratePackageOnBuild=false --artifacts-path /artifacts
if [ -d "$REPO/Samples/.packages" ]; then rm -r "$REPO/Samples/.packages"; fi
ls -la "$NUGETS" | grep 11.0.1
