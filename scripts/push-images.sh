#!/usr/bin/env bash
# C12 Lab 3: builds the API, web, workers and migrations images for linux-arm64 (Fargate's Graviton) and pushes them to
# the environment's ECR repositories, tagged with the git SHA (and latest). C13 moves this to CI.
# The migrations image carries C3's bundles, built here for linux-arm64.
# Usage: scripts/push-images.sh staging   (AWS_PROFILE and AWS_REGION from the environment)
set -euo pipefail
ENV=${1:?usage: scripts/push-images.sh <environment>}
cd "$(dirname "$0")/.."
REGION=${AWS_REGION:-eu-west-2}
ACCOUNT=$(aws sts get-caller-identity --query Account --output text)
REGISTRY="$ACCOUNT.dkr.ecr.$REGION.amazonaws.com"
aws ecr get-login-password --region "$REGION" | docker login --username AWS --password-stdin "$REGISTRY" >/dev/null
export HomeBuildLocalBundle=true # runtime-specific restores keep their lock files under obj/ (Directory.Build.props)
dotnet tool restore >/dev/null

out=src/HomeBuild.Migrations/bundles
mkdir -p "$out"
bundle() { # project context
  local name
  name=$(echo "${2%DbContext}" | tr '[:upper:]' '[:lower:]')
  echo "bundle $name"
  dotnet ef migrations bundle --project "$1" --context "$2" --configuration Release --self-contained \
    --target-runtime linux-arm64 -o "$out/$name-bundle" --force >/dev/null
}
for ctx in Catalogue Sales Tenancy Construction Payments Idempotency Extras Aftercare; do
  bundle src/HomeBuild.Api "${ctx}DbContext"
done
bundle src/HomeBuild.Workers ContractsDbContext

for project in Api Web Workers Migrations; do
  image=$(echo "$project" | tr '[:upper:]' '[:lower:]')
  echo "push homebuild-$ENV-$image"
  log=$(mktemp)
  if ! dotnet publish "src/HomeBuild.$project" -c Release -r linux-arm64 /t:PublishContainer \
    -p:ContainerRegistry="$REGISTRY" -p:ContainerRepository="homebuild-$ENV-$image" >"$log" 2>&1; then
    grep -E "error" "$log"; rm -f "$log"; exit 1
  fi
  grep -E "Pushed image" "$log" | sed "s/$ACCOUNT/<account>/g"; rm -f "$log"
done
echo "tag $(git rev-parse --short=7 HEAD)"
