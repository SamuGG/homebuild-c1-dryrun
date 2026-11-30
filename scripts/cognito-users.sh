#!/usr/bin/env bash
# C4 Lab 2: one user per role in each of two tenants, in the HomeBuild-Identity pool.
# Passwords are generated and written only to $USERS_FILE (outside the repository); nothing secret is printed.
# Usage: AWS_PROFILE=homebuild scripts/cognito-users.sh
set -euo pipefail

STACK=HomeBuild-Identity
REGION=${AWS_REGION:-eu-west-2}
USERS_FILE=${HOMEBUILD_USERS_FILE:-$HOME/homebuild-c4-users.local}
ROLES=(admin sales-agent site-manager buyer)
TENANTS=(a b)

POOL_ID=$(aws cloudformation describe-stacks --stack-name "$STACK" --region "$REGION" \
  --query "Stacks[0].Outputs[?OutputKey=='UserPoolId'].OutputValue" --output text)

# 14+ characters with upper, lower, digit and symbol, as the pool's policy requires.
password() { printf '%s%s' "$(openssl rand -base64 18 | tr -d '/+=')" 'aA1!'; }

umask 077
: > "$USERS_FILE"
for tenant in "${TENANTS[@]}"; do
  for role in "${ROLES[@]}"; do
    email="${role}.${tenant}@example.com"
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
  done
done
echo "passwords written to $USERS_FILE"
