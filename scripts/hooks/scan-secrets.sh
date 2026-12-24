#!/usr/bin/env bash
# Scans the staged state and the whole history behind it for secrets. Copies nothing:
# a temporary commit object points at the blobs `git add` already stored, and is deleted on exit.
# Exit 0 clean, 2 findings (file, line and rule; values redacted).
set -uo pipefail
cd "$(git rev-parse --show-toplevel)"
parent=$(git rev-parse -q --verify HEAD) && parent=(-p "$parent") || parent=()
t=$(git commit-tree "$(git write-tree)" "${parent[@]}" -m "secret scan") || exit 2
trap 'rm -f ".git/objects/${t:0:2}/${t:2}"; rmdir ".git/objects/${t:0:2}" 2>/dev/null' EXIT
betterleaks git . --revision "$t" -c .betterleaks.toml --ignore-file .betterleaksignore --no-allow-signatures \
  --redact --no-banner --no-color --log-level warn --exit-code 2 >&2
rc=$?
[ $rc -eq 2 ] && cat >&2 <<'MSG'
Blocked: a secret, an AWS account ID or a password is in the staged changes or in history.
Fix it in the code: read it from configuration or user-secrets, or use 111122223333 / <account> for an account ID.
Then unstage the file, and remove the copy `git add` left in .git: git prune --expire=now
Never add a real value to .betterleaksignore: revoke and replace it.
MSG
exit $rc
