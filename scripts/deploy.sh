#!/usr/bin/env bash
# One deployment, in order.
#   1. build and push the images for linux-arm64, tagged with the git SHA (scripts/push-images.sh; it builds the bundles);
#   2. point the Migrations stack's task at the new image;
#   3. run the migration task and wait for it to STOP, then read the container's exit code (not just that it started);
#   4. only if it exited 0, deploy Compute: the API, web app and workers move to the new image.
# A failed migration exits non-zero here and Compute is never deployed, so the services keep running the old image.
# Migrations must work with the code that's running now (docs/deploy.md).
# Usage: scripts/deploy.sh staging <cognito-domain-prefix>
#   (AWS_PROFILE and AWS_REGION from the environment; SKIP_PUSH=1 when the commit's images are already pushed)
set -euo pipefail
ENV=${1:?usage: scripts/deploy.sh <environment> <cognito-domain-prefix>}
DOMAIN_PREFIX=${2:?usage: scripts/deploy.sh <environment> <cognito-domain-prefix>}
[ "$ENV" != dev ] || { echo "dev has no deployed apps: run them with the AppHost" >&2; exit 2; }
cd "$(dirname "$0")/.."
REGION=${AWS_REGION:-eu-west-2}
TAG=$(git rev-parse --short=7 HEAD)
CDK=(npx cdk -c "env=$ENV" -c "domainPrefix=$DOMAIN_PREFIX" -c "imageTag=$TAG" --require-approval never)

step() { echo "== $(date +%T) $*"; }

step "1/4 build and push images $TAG"
[ -n "${SKIP_PUSH:-}" ] || scripts/push-images.sh "$ENV"

step "2/4 migration task -> $TAG"
# Only the summary lines and errors are shown, without the account ID (CI's logs are public); the grep never fails the pipeline, cdk's own exit code does (pipefail).
(cd infra && "${CDK[@]}" deploy "HomeBuild-$ENV-Migrations" --exclusively 2>&1 | { grep -iE "✅|❌|Deployment time|failed|error|cannot|denied" | sed -E 's/[0-9]{12}/<account>/g' || true; })

step "3/4 run migrations"
out() { aws cloudformation describe-stacks --region "$REGION" --stack-name "HomeBuild-$ENV-Migrations" \
  --query "Stacks[0].Outputs[?OutputKey=='$1'].OutputValue" --output text; }
cluster=$(out ClusterName)
task=$(aws ecs run-task --region "$REGION" --cluster "$cluster" --task-definition "$(out MigrationsTaskDefinition)" \
  --launch-type FARGATE \
  --network-configuration "awsvpcConfiguration={subnets=[$(out PublicSubnets)],securityGroups=[$(out MigrationsSecurityGroup)],assignPublicIp=ENABLED}" \
  --query "tasks[0].taskArn" --output text)
echo "task ${task##*/}"
aws ecs wait tasks-stopped --region "$REGION" --cluster "$cluster" --tasks "$task"
read -r code reason < <(aws ecs describe-tasks --region "$REGION" --cluster "$cluster" --tasks "$task" \
  --query "tasks[0].[containers[0].exitCode, stoppedReason]" --output text)
logs=$(out LogGroupName)
aws logs tail "$logs" --region "$REGION" --log-stream-name-prefix "migrations/migrations/${task##*/}" --since 1h --format short |
  grep -vE "^\s*$" | tail -20 || true
if [ "$code" != 0 ]; then
  echo "migrations failed (exit code $code; $reason): Compute not deployed, services unchanged" >&2
  exit 1
fi

step "4/4 deploy Compute -> $TAG"
(cd infra && "${CDK[@]}" deploy "HomeBuild-$ENV-Compute" --exclusively 2>&1 | { grep -iE "✅|❌|Deployment time|failed|error|cannot|denied" | sed -E 's/[0-9]{12}/<account>/g' || true; })
step "deployed $TAG"
