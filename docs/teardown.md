# Teardown

Every billed lab ends with the tag query: anything tagged `project=homebuild` that the lab created should be gone.

```bash
aws resourcegroupstaggingapi get-resources --tag-filters Key=project,Values=homebuild \
  --query 'ResourceTagMappingList[].ResourceARN' --profile homebuild
```

The tag index keeps deleted resources for hours: user pools, ENIs, VPC endpoints, security-group rules, ECS clusters, services and tasks, event-source mappings and volumes. Check each ARN with its own `describe`/`get` call before worrying about it; `NotFound` or `INACTIVE` means it's gone.

## Destroying staging

Staging is eleven stacks. Dev's five stacks (`HomeBuild-Identity`, `HomeBuild-Storage-C5`, `HomeBuild-Messaging`, `HomeBuild-Scheduling`, `HomeBuild-Notifications`) stay, and so does `HomeBuild-CI`. First run
`gh variable set STAGING_DOWN --body true`, so that a merge doesn't push images to repositories that are gone (`docs/deploy.md`
says when to delete it). Destroy in this order, because each stack reads outputs of the ones after it:

```bash
C=(-c env=staging -c domainPrefix=<cognito-domain-prefix>)
for s in Compute Operations Migrations Data Registry Network Messaging Scheduling Notifications Storage Identity; do
  npx cdk destroy HomeBuild-staging-$s -e -f "${C[@]}"
done
```

If Compute ends in `DELETE_FAILED` because a target group is in use, run its destroy again: ECS left a listener rule on the
blue/green service's other target group. Seen in C13 and C14.

Then list the stacks: `cdk destroy` can fail and still exit 0. It took 32 minutes in C12 Lab 6: Compute about 16 (the load balancer and Express Mode services) and Data about 7 (RDS).

## What a destroy leaves behind, and how to remove it

| Leftover | Why it's left | Find it | Remove it |
| --- | --- | --- | --- |
| RDS snapshot `homebuild-staging-data-snapshot-…` | Only if the instance has `RemovalPolicy.SNAPSHOT`. Staging uses `DESTROY`: its data is test data that migrations and the seed rebuild. | `aws rds describe-db-snapshots --snapshot-type manual` | `aws rds delete-db-snapshot --db-snapshot-identifier <id>` |
| Log groups `/aws/lambda/HomeBuild-staging-*` (CDK's helper Lambdas: Identity's secret reader, Storage's auto-delete) | Lambda creates them on first run, outside CDK | `aws logs describe-log-groups --log-group-name-prefix /aws/lambda/HomeBuild-staging-` | `aws logs delete-log-group --log-group-name <name>` |
| Task definition `homebuild-staging-homebuild-staging-api:1`, ACTIVE | Express Mode registers its own, outside CDK | `aws ecs list-task-definitions --family-prefix homebuild-staging` | `deregister-task-definition`, then `delete-task-definitions` |
| INACTIVE `homebuild-staging-*` task definition revisions | ECS keeps deregistered revisions (free) | `aws ecs list-task-definitions --status INACTIVE` | `aws ecs delete-task-definitions` (10 per call) |
| SSM `/homebuild/staging/data-protection/{api,web,workers}/key-*` | The apps write their key rings at run time. **Untagged**, so the tag query doesn't list them. | `aws ssm describe-parameters --parameter-filters Key=Name,Option=BeginsWith,Values=/homebuild/staging` | `aws ssm delete-parameter --name <name>`; the next staging creates new keys |
| Retained resources (`RemovalPolicy.RETAIN`) | none: no staging resource uses `RETAIN` (check with `grep -rn RETAIN infra/src`) | `aws cloudformation list-stack-resources` before the destroy | delete by hand with each service's call |
| Non-empty S3 buckets | none: the files bucket has `AutoDeleteObjects` (CDK's helper Lambda empties it before deletion) | `aws s3api list-buckets --query "Buckets[?contains(Name,'staging')]"` | `aws s3 rm s3://<bucket> --recursive`, then `aws s3api delete-bucket` |
| ECR images | none: the repositories have `EmptyOnDelete` | `aws ecr describe-repositories` | — |
| Secrets Manager | none: the RDS master secret and the web client secret go with their stacks | `aws secretsmanager list-secrets --include-planned-deletion` | `delete-secret --force-delete-without-recovery` |
| Elastic IPs, load balancers, unattached volumes, snapshots | none from the stacks: Express Mode's load balancer goes with its services. Check for anything created by hand. | `describe-addresses`, `elbv2 describe-load-balancers`, `describe-volumes --filters Name=status,Values=available`, `describe-snapshots --owner-ids self` | `release-address`, `delete-load-balancer`, `delete-volume`, `delete-snapshot` |

## Kept on purpose after a staging teardown

| Kept | Why | Cost |
| --- | --- | --- |
| `HomeBuild-CI` (role `homebuild-ci-policy-validation`, tagged `env=staging`) and the GitHub OIDC provider (IAM, global) | CI's Access Analyzer step assumes it on every PR | free |
| SSM `/homebuild/staging/Payments/SecretKey`, `/homebuild/staging/Payments/WebhookSecret` | Stripe test-mode values put in place by hand; the next staging reuses them | free (Standard tier) |
| `CDKToolkit` | see below | storage only |
| CloudWatch Transaction Search: the `aws/spans` log group (7-day retention), `/aws/application-signals/data` (CloudWatch creates it without a retention: set it with `aws logs put-retention-policy --log-group-name /aws/application-signals/data --retention-in-days 7`), the log resource policy `HomeBuildTransactionSearch`, and the X-Ray trace destination `CloudWatchLogs` | An account setting for the Region, not part of a stack: CloudWatch accepts OpenTelemetry traces only while it's on (C14 Lab 3) | per GB of spans; nothing when nothing is sent |

## Verifying

1. **Stacks:** `aws cloudformation list-stacks --stack-status-filter CREATE_COMPLETE UPDATE_COMPLETE DELETE_FAILED`. Only dev's five stacks and `HomeBuild-CI` remain, plus `CDKToolkit`.
2. **Tags, in every Region used** (`eu-west-2` for everything, and `us-east-1` for Cost Explorer's anomaly monitor; IAM is global): `get-resources --tag-filters Key=env,Values=staging`. Each ARN listed is either on the kept list or confirmed gone with its own `describe`.
3. **Untagged leftovers:** the SSM name query above.
4. **Cost, the next day:** Cost Explorer grouped by tag `env` (`aws ce get-cost-and-usage --group-by Type=TAG,Key=env`). The day after the teardown, `env$staging` should be zero. Cost data lags by up to 24 hours, so the teardown day itself still shows the hours before it. **`env` must be an active cost allocation tag** (`aws ce list-cost-allocation-tags`); until it is, Cost Explorer can't group by it, and activation applies only to costs from then on.

## Finding a leak (resources outside any stack)

From C12 Lab 6, where three planted resources were found from these sources alone:

1. **Tag query** for `project=homebuild`, minus the kinds known to be stale index entries. What's left, such as an Elastic IP, a volume or a snapshot, gets checked with its own `describe`: an EIP with no association, a volume in `available` state, a snapshot whose source volume is gone.
2. **CloudTrail** event history for creation calls since the teardown (`AllocateAddress`, `CreateVolume`, `CreateSnapshot`, `CreateSecret` …). Events take up to 15 minutes to appear.
3. **Cost Explorer** by service and tag, the next day. EC2-Other (EBS, public IPv4) and Secrets Manager show charges that no stack explains.
4. Remove each one, then repeat steps 1 and 2.

## Guardrails kept on purpose

Budgets, anomaly monitors and subscriptions don't appear in the tag query, so they are listed here.

| Guardrail | What | Why it stays |
| --- | --- | --- |
| AWS Budgets | `homebuild-1usd`, `homebuild-5usd`, `homebuild-10usd` | Email before any real spend grows |
| Cost Anomaly Detection | monitor `homebuild-monitor`, subscription `homebuild-alerts` (daily summary) | Catches unusual spend the budgets don't |
| Cost allocation tags | `project`, `lab`, `env` (active; `env` since C12 Lab 6, 2026-12-13) | Lets Cost Explorer and the budgets split HomeBuild's spend |
| CDK bootstrap | stack `CDKToolkit` in `eu-west-2` (bootstrap version 33) | Every `cdk deploy` needs it; costs nothing while the staging bucket is near empty |

`CDKToolkit` holds: the S3 staging bucket and its policy, the ECR container-assets repository, five IAM roles (CloudFormation execution, deployment action, file publishing, image publishing, lookup) with two policies, and the SSM parameter `/cdk-bootstrap/hnb659fds/version`. Only the bucket and the repository can bill, by storage.
