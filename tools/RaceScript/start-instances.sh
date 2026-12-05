#!/usr/bin/env bash
# C8 Lab 5: two API instances over the local database, trusting a throwaway signing key and webhook secret (as CI trusts
# the user-jwts key). Stripe calls go to a closed local port (Payments__ApiBase): no scenario reaches Stripe. Writes RACE_* to the env file in $1 (outside the repository) for the race script; logs go next to it.
#   tools/RaceScript/start-instances.sh /path/outside/repo/race.env
set -euo pipefail
OUT=${1:?usage: tools/RaceScript/start-instances.sh <env-file>}
DIR=$(dirname "$OUT")
KEY=$(openssl rand -base64 32)
SECRET="whsec_race_$(openssl rand -hex 16)"
umask 077
printf 'RACE_SIGNING_KEY=%s\nRACE_WEBHOOK_SECRET=%s\n' "$KEY" "$SECRET" > "$OUT"

dotnet build src/HomeBuild.Api -v q -nologo > /dev/null
for port in 5081 5082; do
  ASPNETCORE_ENVIRONMENT=Development \
  Cognito__Issuer= \
  Cognito__AllowedClientIds__0=race-script \
  Authentication__Schemes__Bearer__ValidIssuer=race-script \
  Authentication__Schemes__Bearer__SigningKeys__0__Issuer=race-script \
  Authentication__Schemes__Bearer__SigningKeys__0__Value="$KEY" \
  Payments__WebhookSecret="$SECRET" \
  Payments__SecretKey= \
  Payments__ApiBase=http://localhost:5089 \
  nohup dotnet run --no-build --project src/HomeBuild.Api --no-launch-profile --urls "http://localhost:$port" > "$DIR/race-api-$port.log" 2>&1 &
done
for port in 5081 5082; do
  for i in $(seq 1 30); do curl -sf -o /dev/null -H "X-Tenant-Id: 0199a4f0-0000-7000-8003-000000000001" "http://localhost:$port/v1/developments" && break; sleep 1; done
  echo "instance :$port up"
done
