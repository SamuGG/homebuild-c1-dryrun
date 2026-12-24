#!/usr/bin/env bash
# scan-staged.sh: block staged changes that contain this machine's own AWS values.
# Values come from the environment at run time and are never stored or printed.
#   LEAK_ACCOUNT_IDS  space-separated account IDs (e.g. from `aws sts get-caller-identity`)
#   LEAK_PROFILES     space-separated profile names (e.g. from `aws configure list-profiles`)
#   LEAK_EXTRA        optional extra literal values (e.g. an Organizations ID)
# Exit codes: 0 clean, 2 match found, 1 usage error.
set -euo pipefail

# Fill from the AWS CLI only when the caller set nothing (and the CLI exists).
if [[ -z "${LEAK_ACCOUNT_IDS:-}${LEAK_PROFILES:-}${LEAK_EXTRA:-}" ]] && command -v aws >/dev/null; then
  LEAK_PROFILES="$(aws configure list-profiles 2>/dev/null | tr '\n' ' ' || true)"
  ids=""
  for p in $LEAK_PROFILES; do
    ids+=" $(aws sts get-caller-identity --profile "$p" --query Account --output text 2>/dev/null || true)"
  done
  LEAK_ACCOUNT_IDS="$ids"
fi

patterns="$(mktemp)"; names="$(mktemp)"
trap 'rm -f "$patterns" "$names"' EXIT
add() { # rule-name value
  [[ -n "$2" && "$2" != "None" && "$2" != "default" ]] || return 0
  printf '%s\n' "$2" >>"$patterns"; printf '%s\t%s\n' "$2" "$1" >>"$names"
}
for v in ${LEAK_ACCOUNT_IDS:-}; do add aws-account-id "$v"; done
for v in ${LEAK_PROFILES:-};    do add aws-profile-name "$v"; done
for v in ${LEAK_EXTRA:-};       do add local-literal "$v"; done
[[ -s "$patterns" ]] || { echo "scan-staged: no values to look for (set LEAK_ACCOUNT_IDS / LEAK_PROFILES)" >&2; exit 0; }

# Walk the added lines of the staged diff, tracking file and new line number.
found=0
while IFS= read -r hit; do
  echo "$hit"; found=1
done < <(
  git diff --cached -U0 --no-color --no-ext-diff | awk -v pf="$patterns" -v nf="$names" '
    BEGIN { while ((getline l < pf) > 0) pats[++n]=l
            while ((getline l < nf) > 0) { split(l, a, "\t"); rule[a[1]]=a[2] } }
    /^\+\+\+ / { f=substr($0,7); next }
    /^@@ / { split($3, h, ","); ln=substr(h[1],2)+0; next }
    /^\+/ { line=substr($0,2)
            for (i=1;i<=n;i++) {
              p=pats[i]; s=line
              # whole-token match: value not glued to letters/digits/_/-
              while ((k=index(s,p))>0) {
                pre=(k>1)?substr(s,k-1,1):""; post=substr(s,k+length(p),1)
                if (pre !~ /[A-Za-z0-9_-]/ && post !~ /[A-Za-z0-9_-]/) { printf "%s:%d: %s\n", f, ln, rule[p]; break }
                s=substr(s,k+length(p))
              }
            }
            ln++ }'
)
if (( found )); then
  echo "scan-staged: blocked. Replace the values above with placeholders or configuration." >&2
  exit 2
fi
