#!/usr/bin/env python3
"""C12 Lab 4: validates every IAM policy in synthesised CDK templates with IAM Access Analyzer.

Usage: scripts/validate-policies.py <cdk.out directory>...
Identity policies (inline and AWS::IAM::Policy), role trust policies and resource policies (S3 buckets, SQS queues,
SNS topics) are validated. CloudFormation tokens are replaced
with well-formed placeholders first, so Access Analyzer judges the policy's shape, not the token. Exits 1 if any finding
is a SECURITY_WARNING or an ERROR; warnings and suggestions are printed but don't fail.
Needs AWS credentials allowed access-analyzer:ValidatePolicy (CI: the HomeBuild-CI stack's role).
"""

import glob
import json
import subprocess
import sys

ACCOUNT = "111122223333"  # placeholder: no real account ID in the request
REGION = "eu-west-2"
# Resource policies by CloudFormation type, with Access Analyzer's service-specific check where it has one (S3);
# SQS and SNS policies get the generic resource-policy checks.
RESOURCE_POLICIES = {"AWS::S3::BucketPolicy": "AWS::S3::Bucket", "AWS::SQS::QueuePolicy": None, "AWS::SNS::TopicPolicy": None}
FAIL_ON = {"SECURITY_WARNING", "ERROR"}


# The resource part of a placeholder ARN for each service, so Access Analyzer sees a well-formed ARN.
RESOURCE_SHAPE = {
    "ecr": "repository/placeholder",
    "logs": "log-group:placeholder",
    "secretsmanager": "secret:placeholder",
    "cognito-idp": "userpool/eu-west-2_placeholder",
    "ssm": "parameter/placeholder",
    "scheduler": "schedule/placeholder/placeholder",
    "lambda": "function:placeholder",
    "kms": "key/placeholder",
}


def placeholder_arn(service: str) -> str:
    if service == "s3":
        return "arn:aws:s3:::placeholder"
    if service in ("iam", "sts"):
        return f"arn:aws:iam::{ACCOUNT}:role/placeholder"
    if service == "federated":
        return f"arn:aws:iam::{ACCOUNT}:oidc-provider/token.actions.githubusercontent.com"
    return f"arn:aws:{service}:{REGION}:{ACCOUNT}:{RESOURCE_SHAPE.get(service, 'placeholder')}"


PSEUDO = {"AWS::AccountId": ACCOUNT, "AWS::Partition": "aws", "AWS::Region": REGION, "AWS::URLSuffix": "amazonaws.com"}


def is_intrinsic(value) -> bool:
    return isinstance(value, dict) and len(value) == 1 and next(iter(value)).startswith(("Fn::", "Ref"))


def resolve(value, service: str):
    """Replaces CloudFormation intrinsics with placeholders of the right shape; plain objects are resolved inside."""
    if isinstance(value, list):
        return [resolve(v, service) for v in value]
    if is_intrinsic(value):
        if "Fn::Join" in value:
            separator, parts = value["Fn::Join"]
            return separator.join(join_part(p, i, service) for i, p in enumerate(parts))
        if "Ref" in value and value["Ref"] in PSEUDO:
            return PSEUDO[value["Ref"]]
        return placeholder_arn(service)
    if isinstance(value, dict):
        return {k: resolve(v, service) for k, v in value.items()}
    return value


def join_part(part, index: int, service: str) -> str:
    """A token that starts a join is an ARN (a bucket's or queue's Arn); later tokens are names or IDs."""
    if isinstance(part, str):
        return part
    if isinstance(part, dict) and part.get("Ref") in PSEUDO:
        return PSEUDO[part["Ref"]]
    return placeholder_arn(service) if index == 0 else "placeholder"


def service_of(statement) -> str:
    actions = statement.get("Action", [])
    first = actions[0] if isinstance(actions, list) else actions
    return first.split(":")[0] if isinstance(first, str) and ":" in first else "iam"


def clean(document):
    statements = document["Statement"] if isinstance(document["Statement"], list) else [document["Statement"]]
    out = []
    for statement in statements:
        statement = dict(statement)
        service = service_of(statement)
        for key in ("Resource", "NotResource", "Condition"):
            if key in statement:
                statement[key] = resolve(statement[key], service)
        if "Principal" in statement:
            principal = statement["Principal"]
            statement["Principal"] = {k: resolve(v, "federated" if k == "Federated" else "iam") for k, v in principal.items()} \
                if isinstance(principal, dict) else principal
        out.append(statement)
    return {"Version": document.get("Version", "2012-10-17"), "Statement": out}


def policies(template_path):
    resources = json.load(open(template_path)).get("Resources", {})
    for logical_id, resource in resources.items():
        kind, props = resource["Type"], resource.get("Properties", {})
        if kind in ("AWS::IAM::Policy", "AWS::IAM::ManagedPolicy"):
            yield logical_id, "IDENTITY_POLICY", props["PolicyDocument"]
        elif kind in RESOURCE_POLICIES:
            yield logical_id, kind, props["PolicyDocument"]
        elif kind == "AWS::IAM::Role":
            yield logical_id, "TRUST", props["AssumeRolePolicyDocument"]
            for inline in props.get("Policies", []):
                yield logical_id, "IDENTITY_POLICY", inline["PolicyDocument"]


def validate(kind, document):
    command = ["aws", "accessanalyzer", "validate-policy", "--output", "json", "--policy-document", json.dumps(clean(document))]
    if kind == "TRUST":
        command += ["--policy-type", "RESOURCE_POLICY", "--validate-policy-resource-type", "AWS::IAM::AssumeRolePolicyDocument"]
    elif kind in RESOURCE_POLICIES:
        command += ["--policy-type", "RESOURCE_POLICY"]
        if RESOURCE_POLICIES[kind]:
            command += ["--validate-policy-resource-type", RESOURCE_POLICIES[kind]]
    else:
        command += ["--policy-type", "IDENTITY_POLICY"]
    result = subprocess.run(command, capture_output=True, text=True, check=True)
    return json.loads(result.stdout)["findings"]


def main(directories):
    checked, failed = 0, 0
    seen = set()
    for directory in directories:
        for template in sorted(glob.glob(f"{directory}/*.template.json")):
            stack = template.rsplit("/", 1)[-1].removesuffix(".template.json")
            if stack in seen:
                continue
            seen.add(stack)
            for logical_id, kind, document in policies(template):
                checked += 1
                for finding in validate(kind, document):
                    level = finding["findingType"]
                    print(f"{level:16} {stack}/{logical_id} ({kind}): {finding['issueCode']}: {finding['findingDetails']}")
                    failed += level in FAIL_ON
    print(f"{checked} policies validated; {failed} security warnings or errors")
    return 1 if failed else 0


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    sys.exit(main(sys.argv[1:]))
