#!/usr/bin/env bash
# A deployed environment's addresses, as key=value lines (for $GITHUB_OUTPUT or eval):
# api and web (Compute), login (managed login domain) and devtools (the dev-tools client ID, Identity).
# Usage: scripts/stack-urls.sh <environment>   (AWS credentials and AWS_REGION from the environment)
set -euo pipefail
ENV=${1:?usage: scripts/stack-urls.sh <environment>}
REGION=${AWS_REGION:-eu-west-2}
out() { aws cloudformation describe-stacks --region "$REGION" --stack-name "HomeBuild-$ENV-$1" \
  --query "Stacks[0].Outputs[?OutputKey=='$2'].OutputValue" --output text; }
https() { case "$1" in https://*) echo "$1" ;; *) echo "https://$1" ;; esac; }
echo "api=$(https "$(out Compute ApiEndpoint)")"
echo "web=$(https "$(out Compute WebEndpoint)")"
echo "login=$(out Identity ManagedLoginDomain)"
echo "devtools=$(out Identity DevToolsClientId)"
