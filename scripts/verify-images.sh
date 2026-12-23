#!/usr/bin/env bash
# The gate before a deployment: every image of this commit, and the migration bundles inside the migrations image, must
# carry a provenance attestation from this repository's main.yml, run on main for this commit; and no image may have a
# critical finding in its ECR scan, unless security/accepted-findings.txt lists it.
# Writes the verified digests to artifacts/verified-images; promote-images.sh copies those, so a tag moved after this
# check changes nothing.
# Usage: scripts/verify-images.sh staging   (AWS credentials, AWS_REGION and GH_TOKEN from the environment)
set -euo pipefail
ENV=${1:?usage: scripts/verify-images.sh <environment>}
cd "$(dirname "$0")/.."
REGION=${AWS_REGION:-eu-west-2}
REPO=${GITHUB_REPOSITORY:-$(gh repo view --json nameWithOwner --jq .nameWithOwner)}
TAG=$(git rev-parse --short=7 HEAD)
ACCOUNT=$(aws sts get-caller-identity --query Account --output text)
REGISTRY="$ACCOUNT.dkr.ecr.$REGION.amazonaws.com"
aws ecr get-login-password --region "$REGION" | docker login --username AWS --password-stdin "$REGISTRY" >/dev/null

verify() { # subject name
  local out
  if out=$(gh attestation verify "$1" --repo "$REPO" --signer-workflow "$REPO/.github/workflows/main.yml" \
    --source-ref refs/heads/main --source-digest "$(git rev-parse HEAD)" --deny-self-hosted-runners 2>&1); then
    echo "verified $2"
  else
    echo "$out" | sed "s/$ACCOUNT/<account>/g" >&2
    echo "NOT VERIFIED $2: nothing deployed" >&2
    exit 1
  fi
}

scan() { # repository digest
  aws ecr wait image-scan-complete --region "$REGION" --repository-name "$1" --image-id imageDigest="$2"
  local findings critical
  # On its own line, so a failed call stops the script instead of reading as "nothing found".
  findings=$(aws ecr describe-image-scan-findings --region "$REGION" --repository-name "$1" --image-id imageDigest="$2" \
    --query "imageScanFindings.findings[?severity=='CRITICAL'].name" --output json)
  critical=$(python3 - "$findings" <<'PY'
import json, re, sys
accepted = set(re.findall(r"^CVE-[0-9-]+", open("security/accepted-findings.txt").read(), re.M))
print(" ".join(sorted(set(json.loads(sys.argv[1]) or []) - accepted)))
PY
  )
  if [ -n "$critical" ]; then
    echo "CRITICAL in $1: $critical: nothing deployed" >&2
    exit 1
  fi
  echo "scanned  $1: no critical finding"
}

mkdir -p artifacts
verified=$(mktemp)
for image in api web workers migrations; do
  digest=$(aws ecr describe-images --region "$REGION" --repository-name "homebuild-$ENV-$image" \
    --image-ids imageTag="$TAG" --query "imageDetails[0].imageDigest" --output text)
  verify "oci://$REGISTRY/homebuild-$ENV-$image@$digest" "$image $TAG $digest"
  scan "homebuild-$ENV-$image" "$digest"
  echo "$image $digest" >> "$verified"
done

# digest is now the migrations image's: check the bundles it really carries.
bundles=$(mktemp -d)
container=$(docker create -q --platform linux/arm64 "$REGISTRY/homebuild-$ENV-migrations@$digest")
docker cp -q "$container:/app/bundles/." "$bundles"
docker rm "$container" >/dev/null
for bundle in "$bundles"/*-bundle; do
  verify "$bundle" "${bundle##*/}"
done
rm -rf "$bundles"
mv "$verified" artifacts/verified-images