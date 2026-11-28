#!/usr/bin/env bash
# Manual Cognito sign-in with curl (authorization code + PKCE), the same flow as bruno-interactive/ (C4 Lab 3),
# for when Bruno's own login window can't finish. Reads baseUrl, cognitoDomain, clientId and tenantId from
# bruno-interactive/environments/dev.yml, opens the sign-in page in the default browser, and asks you to paste the
# address the browser ends on (http://localhost:8080/callback?code=…; the page itself fails to load, which is fine).
# It prints only the HTTP status and whether /me's clientId matches: never the code or the tokens.
set -euo pipefail
repo=$(cd "$(dirname "$0")/.." && pwd)
env_file="$repo/bruno-interactive/environments/dev.yml"
var() { awk -v n="$1" '$0 ~ "name: "n"$" {getline; sub(/^ *value: */, ""); gsub(/"/, ""); print; exit}' "$env_file"; }
base_url=$(var baseUrl); domain=$(var cognitoDomain); client_id=$(var clientId); tenant=$(var tenantId)
redirect=http://localhost:8080/callback

b64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }
verifier=$(openssl rand 48 | b64url)
challenge=$(printf '%s' "$verifier" | openssl dgst -sha256 -binary | b64url)
state=$(openssl rand 16 | b64url)

open "$domain/oauth2/authorize?response_type=code&client_id=$client_id&redirect_uri=$redirect&scope=openid+email+profile&code_challenge_method=S256&code_challenge=$challenge&state=$state"
printf 'Sign in in the browser, then paste the address it ends on (input hidden) and press Return: '
read -rs callback; echo

query=${callback#*\?}
param() { printf '%s' "$query" | tr '&' '\n' | sed -n "s/^$1=//p" | head -1; }
[[ "$(param state)" == "$state" ]] || { echo "state does not match: not this sign-in's callback" >&2; exit 1; }
code=$(param code); [[ -n "$code" ]] || { echo "no code in that address" >&2; exit 1; }

token=$(curl -sS -X POST "$domain/oauth2/token" -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode grant_type=authorization_code --data-urlencode "client_id=$client_id" \
  --data-urlencode "code=$code" --data-urlencode "redirect_uri=$redirect" --data-urlencode "code_verifier=$verifier" \
  | python3 -c 'import json,sys; d=json.load(sys.stdin); print(d.get("access_token") or ""); sys.exit(0 if "access_token" in d else print("token error:", d.get("error"), file=sys.stderr) or 1)')

body=$(mktemp); trap 'rm -f "$body"' EXIT
status=$(curl -sS -o "$body" -w '%{http_code}' "$base_url/me" -H "Authorization: Bearer $token" -H "X-Tenant-Id: $tenant")
echo "GET $base_url/me → $status"
CID="$client_id" python3 -c 'import json,os,sys
try: d=json.load(open(sys.argv[1]))
except Exception: sys.exit("response is not JSON")
print("clientId matches:", d.get("clientId") == os.environ["CID"])' "$body"
