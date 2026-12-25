#!/usr/bin/env bash
# The C14 game day, on staging only: the contract worker loses its permission to write contracts to S3.
#   scripts/incident.sh start   waits 5 to 15 minutes (random, not shown), then adds an inline deny policy to the worker's role
#   scripts/incident.sh stop    removes it, and checks that it's gone (it doesn't end a start that's still waiting: Ctrl-C does)
#   scripts/incident.sh status  says whether it's there
# WAIT_SECONDS=0 skips the wait, to test both directions. AWS credentials and AWS_REGION come from the environment.
set -euo pipefail
usage() { sed -n '2,6s/^# \{0,1\}//p' "$0" >&2; exit 64; }
[ $# -eq 1 ] || usage

# Fixed, never an argument: the script can't be pointed at production.
STACK=HomeBuild-staging-Messaging
ROLE=homebuild-staging-worker-contracts
POLICY=game-day-deny-contract-writes

present() {
  local names
  names=$(aws iam list-role-policies --role-name "$ROLE" --query PolicyNames --output text) || exit 1
  [[ " ${names//$'\t'/ } " == *" $POLICY "* ]]
}

# The role must be the one staging's own stack created, and carry staging's tag.
check_target() {
  local owned env
  owned=$(aws cloudformation describe-stack-resources --stack-name "$STACK" \
    --query "StackResources[?ResourceType=='AWS::IAM::Role' && PhysicalResourceId=='$ROLE'].PhysicalResourceId" --output text)
  env=$(aws iam list-role-tags --role-name "$ROLE" --query "Tags[?Key=='env'].Value" --output text)
  [ "$owned" = "$ROLE" ] && [ "$env" = staging ] || { echo "refused: $ROLE isn't staging's contract worker role" >&2; exit 2; }
}

case "$1" in
  start)
    check_target
    wait=${WAIT_SECONDS:-$((300 + RANDOM % 601))}
    [[ "$wait" =~ ^[0-9]+$ ]] || { echo "WAIT_SECONDS must be a number" >&2; exit 64; }
    echo "armed; to call it off: Ctrl-C here while it waits, then scripts/incident.sh stop"
    sleep "$wait"
    # Only the contracts prefix is named, and a deny beats every allow. The bucket's name isn't needed.
    aws iam put-role-policy --role-name "$ROLE" --policy-name "$POLICY" --policy-document \
      '{"Version":"2012-10-17","Statement":[{"Effect":"Deny","Action":"s3:PutObject","Resource":"arn:aws:s3:::*/contracts/*"}]}'
    ;;
  stop)
    if present; then aws iam delete-role-policy --role-name "$ROLE" --policy-name "$POLICY"; fi
    if present; then echo "still there: $POLICY on $ROLE" >&2; exit 1; fi
    echo "$(date -u +%FT%TZ) no deny policy on $ROLE"
    ;;
  status)
    if present; then echo "deny policy present"; else echo "no deny policy"; fi
    ;;
  *) usage ;;
esac
