#!/usr/bin/env bash
# Migrations for local development, run by the AppHost before the API starts.
# Builds the migration bundles for this machine (CI's are linux-arm64 and don't run on a Mac), applies them in CI's order
# as the database owner, then gives homebuild_app (created NOLOGIN by the Tenancy migration) its login.
# Needs: OWNER_CONNECTION (the AppHost's PostgreSQL as its superuser) and APP_PASSWORD (an AppHost secret parameter).
set -euo pipefail
: "${OWNER_CONNECTION:?OWNER_CONNECTION is not set}"
: "${APP_PASSWORD:?APP_PASSWORD is not set}"
cd "$(dirname "$0")/.."
out=artifacts/local-bundles
mkdir -p "$out"
dotnet tool restore >/dev/null
# The design-time factories require it, to build a bundle and to run one.
export HOMEBUILD_MIGRATIONS_CONNECTION="$OWNER_CONNECTION"
export HomeBuildLocalBundle=true # no lock-file writes from these runtime-specific builds (Directory.Build.props)

bundle() { # project context
  local name
  name=$(echo "${2%DbContext}" | tr '[:upper:]' '[:lower:]')
  dotnet ef migrations bundle --project "$1" --context "$2" --configuration Release -o "$out/$name-bundle" --force >/dev/null
  echo "applying $2"
  "$out/$name-bundle" --connection "$OWNER_CONNECTION"
}

for ctx in Catalogue Sales Tenancy Construction Payments Idempotency Extras Aftercare; do
  bundle src/HomeBuild.Api "${ctx}DbContext"
done
bundle src/HomeBuild.Workers ContractsDbContext

# The password is a parameter, never printed: the statement goes to psql on standard input, not the command line.
printf "ALTER ROLE homebuild_app LOGIN PASSWORD '%s';\n" "$APP_PASSWORD" | scripts/local-psql.sh -q
echo "homebuild_app can log in"
