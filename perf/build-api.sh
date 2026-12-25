#!/usr/bin/env bash
# Builds the API image that we deploy (linux-arm64, Release) into the local Docker, as homebuild-api:latest.
set -euo pipefail
cd "$(dirname "$0")/.."
# HomeBuildLocalBundle keeps this runtime-specific restore out of the committed lock files (Directory.Build.props).
HomeBuildLocalBundle=true dotnet publish src/HomeBuild.Api -c Release -r linux-arm64 /t:PublishContainer -v q --nologo
