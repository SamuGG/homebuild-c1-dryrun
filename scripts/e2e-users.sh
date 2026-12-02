#!/usr/bin/env bash
# C6 Lab 5: the journeys' users. Reuses C4's script (idempotent: existing users and their passwords are kept, memberships
# are rewritten), then signs in once per user through the real pool and saves Playwright's storage state in
# tests/HomeBuild.E2E.Tests/.auth/ (ignored by git: it holds session cookies).
# Needs: HOMEBUILD_USERS_FILE (inside the workspace), the API and web app running, AWS credentials for the user script.
# The tokens live in the encrypted session cookie, so a web app restart keeps the session; sign in again when the cookie (8 h) or the refresh token (1 day) expires.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${HOMEBUILD_USERS_FILE:?set HOMEBUILD_USERS_FILE to the users file inside the workspace}"
scripts/cognito-users.sh
HOMEBUILD_E2E=1 HOMEBUILD_E2E_SIGNIN=1 HOMEBUILD_TEST_USERS="$HOMEBUILD_USERS_FILE" \
  dotnet test --project tests/HomeBuild.E2E.Tests --treenode-filter "/*/*/SignIn/*"
