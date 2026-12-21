#!/usr/bin/env bash
# Promotion: copies this commit's images from one environment's ECR repositories to the next one's, by digest.
# Nothing is rebuilt; the target's tag points at the exact manifest the source environment tested.
# Usage: scripts/promote-images.sh staging production   (AWS credentials and AWS_REGION from the environment)
set -euo pipefail
FROM=${1:?usage: scripts/promote-images.sh <from> <to>}
TO=${2:?usage: scripts/promote-images.sh <from> <to>}
cd "$(dirname "$0")/.."
REGION=${AWS_REGION:-eu-west-2}
TAG=$(git rev-parse --short=7 HEAD)
ACCOUNT=$(aws sts get-caller-identity --query Account --output text)
REGISTRY="$ACCOUNT.dkr.ecr.$REGION.amazonaws.com"
aws ecr get-login-password --region "$REGION" | docker login --username AWS --password-stdin "$REGISTRY" >/dev/null
for image in api web workers migrations; do
  digest=$(aws ecr describe-images --region "$REGION" --repository-name "homebuild-$FROM-$image" \
    --image-ids imageTag="$TAG" --query "imageDetails[0].imageDigest" --output text)
  # --prefer-index=false: a single-platform image is copied as it is; by default imagetools wraps it in a new index,
  # whose digest isn't the one staging tested.
  docker buildx imagetools create --prefer-index=false --tag "$REGISTRY/homebuild-$TO-$image:$TAG" "$REGISTRY/homebuild-$FROM-$image@$digest" >/dev/null
  copied=$(aws ecr describe-images --region "$REGION" --repository-name "homebuild-$TO-$image" \
    --image-ids imageTag="$TAG" --query "imageDetails[0].imageDigest" --output text)
  [ "$copied" = "$digest" ] || { echo "homebuild-$TO-$image:$TAG is $copied, not $digest" >&2; exit 1; }
  echo "$image $TAG $digest"
done
