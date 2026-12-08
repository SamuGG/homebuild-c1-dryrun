#!/usr/bin/env bash
# C4 Lab 2: one user per role in each of two tenants, in the HomeBuild-Identity pool.
# Passwords are generated and written only to $USERS_FILE (outside the repository); nothing secret is printed.
# Usage: AWS_PROFILE=homebuild scripts/cognito-users.sh
set -euo pipefail

STACK=HomeBuild-Identity
REGION=${AWS_REGION:-eu-west-2}
USERS_FILE=${HOMEBUILD_USERS_FILE:?set HOMEBUILD_USERS_FILE to a path inside the workspace (passwords never go to the home folder)}
ROLES=(admin sales-agent site-manager buyer)
TENANTS=(a b)
# C4 Lab 5: tenant a is C2's demo tenant (the fixed data); tenant b is the first of the C3 seed's 20 tenants.
tenant_id() { case "$1" in a) echo 0199a4f0-0000-7000-8003-000000000001 ;; b) echo 0199a4f0-0000-7000-8004-000000000001 ;; esac; }
# Memberships go into the local database as the owner (the app role can only read them).
PSQL=(scripts/local-psql.sh -q) # C11 Lab 3: the AppHost's PostgreSQL (was docker compose exec postgres)

POOL_ID=$(aws cloudformation describe-stacks --stack-name "$STACK" --region "$REGION" \
  --query "Stacks[0].Outputs[?OutputKey=='UserPoolId'].OutputValue" --output text)

# 14+ characters with upper, lower, digit and symbol, as the pool's policy requires.
password() { printf '%s%s' "$(openssl rand -base64 18 | tr -d '/+=')" 'aA1!'; }

umask 077
touch "$USERS_FILE"
for tenant in "${TENANTS[@]}"; do
  for role in "${ROLES[@]}"; do
    email="${role}.${tenant}@example.com"
    if aws cognito-idp admin-get-user --region "$REGION" --user-pool-id "$POOL_ID" --username "$email" >/dev/null 2>&1; then
      # Re-runnable: an existing user keeps its password; only the membership is (re)written.
      echo "exists  $email"
    else
    pw=$(password)
    aws cognito-idp admin-create-user --region "$REGION" --user-pool-id "$POOL_ID" --username "$email" \
      --user-attributes Name=email,Value="$email" Name=email_verified,Value=true \
      --message-action SUPPRESS >/dev/null
    aws cognito-idp admin-set-user-password --region "$REGION" --user-pool-id "$POOL_ID" --username "$email" \
      --password "$pw" --permanent
    aws cognito-idp admin-add-user-to-group --region "$REGION" --user-pool-id "$POOL_ID" --username "$email" \
      --group-name "$role"
    printf '%s %s %s %s\n' "$tenant" "$role" "$email" "$pw" >> "$USERS_FILE"
    echo "created $email ($role, tenant $tenant)"
    fi
    sub=$(aws cognito-idp admin-get-user --region "$REGION" --user-pool-id "$POOL_ID" --username "$email" \
      --query "UserAttributes[?Name=='sub'].Value" --output text)
    "${PSQL[@]}" -c "INSERT INTO tenancy.tenant_memberships (sub, tenant_id, roles) VALUES ('$sub', '$(tenant_id "$tenant")', '{$role}')
      ON CONFLICT (sub) DO UPDATE SET tenant_id = EXCLUDED.tenant_id, roles = EXCLUDED.roles;"
  done
done
echo "passwords written to $USERS_FILE"
