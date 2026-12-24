#!/usr/bin/env bash
# Builds the API, web, workers and migrations images for linux-arm64 (Fargate's Graviton) and pushes them to
# the environment's ECR repositories, tagged with the git SHA (and latest).
# The migrations image carries the bundles, built here for linux-arm64.
# Writes each image's manifest and a checksums file (digest, name) to artifacts/images, for attestation.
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

# The design-time factories require it; building a bundle never connects.
export HOMEBUILD_MIGRATIONS_CONNECTION="Host=unused"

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

TAG=$(git rev-parse --short=7 HEAD)
rm -rf artifacts/images
mkdir -p artifacts/images
for project in Api Web Workers Migrations; do
  image=$(echo "$project" | tr '[:upper:]' '[:lower:]')
  echo "push homebuild-$ENV-$image"
  log=$(mktemp)
  if ! dotnet publish "src/HomeBuild.$project" -c Release -r linux-arm64 /t:PublishContainer \
    -p:ContainerRegistry="$REGISTRY" -p:ContainerRepository="homebuild-$ENV-$image" >"$log" 2>&1; then
    grep -E "error" "$log"; rm -f "$log"; exit 1
  fi
  grep -E "Pushed image" "$log" | sed "s/$ACCOUNT/<account>/g"; rm -f "$log"
  # The names carry no registry: it contains the account ID, and attestations are public.
  manifest="artifacts/images/homebuild-$image.json"
  aws ecr batch-get-image --region "$REGION" --repository-name "homebuild-$ENV-$image" --image-ids imageTag="$TAG" \
    --query "images[0].imageManifest" --output json | python3 -c "import json, sys; sys.stdout.write(json.load(sys.stdin))" > "$manifest"
  digest=$(aws ecr describe-images --region "$REGION" --repository-name "homebuild-$ENV-$image" --image-ids imageTag="$TAG" \
    --query "imageDetails[0].imageDigest" --output text)
  [ "sha256:$(openssl dgst -sha256 -r "$manifest" | cut -d' ' -f1)" = "$digest" ] || { echo "$manifest doesn't match $digest" >&2; exit 1; }
  echo "${digest#sha256:}  homebuild-$image" >> artifacts/images/checksums.txt
done
echo "tag $TAG"