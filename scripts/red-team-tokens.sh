#!/usr/bin/env bash
# C4 Lab 6: mints the red team's tokens from the local test issuer (dotnet user-jwts), shaped like Cognito's.
# Writes NAME=value lines to the file in $1 (outside the repository, or $GITHUB_ENV in CI) and masks them in CI.
# The API must trust the user-jwts key (Authentication__Schemes__Bearer__SigningKeys__0__Value) and client ci-dev-tools.
set -euo pipefail
OUT=${1:?usage: scripts/red-team-tokens.sh <env-file>}
PROJECT=src/HomeBuild.Api
CLIENT=ci-dev-tools

# Subjects are GUIDs, like Cognito's; scripts/red-team-memberships.sql gives them their tenants.
BUYER_A=0199a4f0-0000-7000-8006-0000000000a1
BUYER_B=0199a4f0-0000-7000-8006-0000000000b1
BUYER_C=0199a4f0-0000-7000-8006-0000000000c1
# C7 Lab 4: seeded in construction.site_assignments for Orchard Fields only.
SITE_MANAGER_B=0199a4f0-0000-7000-8007-0000000000b1

mint() { # name token_use groups
  dotnet user-jwts create --project "$PROJECT" --audience http://localhost:5080 --name "$1" \
    --claim token_use="$2" --claim client_id="$CLIENT" --claim cognito:groups="$3" --output token
}

buyer_a=$(mint "$BUYER_A" access buyer)
buyer_b=$(mint "$BUYER_B" access buyer)
buyer_c=$(mint "$BUYER_C" access buyer)
id_token=$(mint "$BUYER_A" id buyer)
site_manager_b=$(mint "$SITE_MANAGER_B" access site-manager)
# Role escalation: buyer A's token with "admin" written into the payload; header and signature unchanged.
forged=$(python3 -I - "$buyer_a" <<'PY'
import base64, json, sys
header, payload, signature = sys.argv[1].split(".")
claims = json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))
claims["cognito:groups"] = ["buyer", "admin"]
edited = base64.urlsafe_b64encode(json.dumps(claims, separators=(",", ":")).encode()).rstrip(b"=").decode()
print(f"{header}.{edited}.{signature}")
PY
)

for pair in "RT_BUYER_A=$buyer_a" "RT_BUYER_B=$buyer_b" "RT_BUYER_C=$buyer_c" "RT_ID_TOKEN=$id_token" "RT_FORGED_ADMIN=$forged" "RT_SITE_MANAGER_B=$site_manager_b"; do
  [[ -n "${GITHUB_ACTIONS:-}" ]] && echo "::add-mask::${pair#*=}"
  echo "$pair" >> "$OUT"
done
echo "red-team tokens written"
