# Teardown

Every billed lab ends with the tag query: anything tagged `project=homebuild` that the lab created should be gone.

```bash
aws resourcegroupstaggingapi get-resources --tag-filters Key=project,Values=homebuild \
  --query 'ResourceTagMappingList[].ResourceARN' --profile homebuild
```

The tag index keeps deleted Cognito user pools for hours; check an ARN with `aws cognito-idp describe-user-pool` before worrying about it.

## Guardrails kept on purpose

Budgets, anomaly monitors and subscriptions don't appear in the tag query, so they are listed here.

| Guardrail | What | Why it stays |
| --- | --- | --- |
| AWS Budgets | `homebuild-1usd`, `homebuild-5usd`, `homebuild-10usd` | Email before any real spend grows |
| Cost Anomaly Detection | monitor `homebuild-monitor`, subscription `homebuild-alerts` (daily summary) | Catches unusual spend the budgets don't |
| Cost allocation tags | `project`, `lab` (active) | Lets Cost Explorer and the budgets split HomeBuild's spend |
| CDK bootstrap | stack `CDKToolkit` in `eu-west-2` (bootstrap version 33) | Every `cdk deploy` needs it; costs nothing while the staging bucket is near empty |

`CDKToolkit` holds: the S3 staging bucket and its policy, the ECR container-assets repository, five IAM roles (CloudFormation execution, deployment action, file publishing, image publishing, lookup) with two policies, and the SSM parameter `/cdk-bootstrap/hnb659fds/version`. Only the bucket and the repository can bill, by storage.
