#!/usr/bin/env bash
# Shared by the build scripts: the repository root, the folder of the local Xpandables packages (XPANDABLES_NUGETS,
# default ../Nugets next to the repository) and their host paths for docker -v.
REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
NUGETS="${XPANDABLES_NUGETS:-$REPO/../Nugets}"
mkdir -p "$NUGETS"
NUGETS="$(cd "$NUGETS" && pwd)"
# Git Bash on Windows hands Docker a Windows path; elsewhere the path is used as is.
host() { (cd "$1" && (pwd -W 2>/dev/null || pwd)); }
REPO_HOST="$(host "$REPO")"
NUGETS_HOST="$(host "$NUGETS")"
export MSYS_NO_PATHCONV=1
