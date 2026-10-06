#!/usr/bin/env bash
# Re-packs every Xpandables library (Release) into C:\Users\Kamersoft\Software\Nugets and clears the samples' package
# folder, so the samples restore the bits just packed (the version stays 10.1.0).
set -euo pipefail
cd "$(dirname "$0")/../.."
MSYS_NO_PATHCONV=1 docker run --rm \
  -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v "C:/Users/Kamersoft/Software/Nugets:/nugets" \
  -v xnet-nuget:/root/.nuget/packages -v xnet-art-pack:/artifacts -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet pack Xpandables.Net.slnx -c Release -o /nugets -p:GeneratePackageOnBuild=false --artifacts-path /artifacts
if [ -d Samples/.packages ]; then rm -r Samples/.packages; fi
ls -la /c/Users/Kamersoft/Software/Nugets | grep 10.1.0
