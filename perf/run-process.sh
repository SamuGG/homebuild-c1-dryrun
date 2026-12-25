#!/usr/bin/env bash
# Runs the Release build of the API as a process on this Mac, so the diagnostic tools can attach to it. Stop it with Ctrl+C.
# Judge changes in the container (measure.sh); look for causes here. Set DOTNET_* variables before the command as needed.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build src/HomeBuild.Api -c Release -v q --nologo >&2
Database__Password=$(dotnet aspire secret get Parameters:app-password 2>/dev/null | tail -1) || true
[ -n "$Database__Password" ] || { echo "No app-password in the AppHost's secrets" >&2; exit 1; }
export Database__Password
export ConnectionStrings__HomeBuild="Host=localhost;Port=5432;Database=homebuild;Username=homebuild_app"
# CI, not Development: no launch profile, no SQL in the log, no settings from AWS. The relay off, or it marks dev's messages as sent.
export ASPNETCORE_ENVIRONMENT=CI Messaging__RelayEnabled=false ASPNETCORE_URLS="http://localhost:${PORT:-5090}"
cd src/HomeBuild.Api
exec dotnet bin/Release/net11.0/HomeBuild.Api.dll
