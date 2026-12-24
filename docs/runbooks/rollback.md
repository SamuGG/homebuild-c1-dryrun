# Rolling back the API

The API deploys blue/green (ADR-0019): each release starts as green tasks, the release check calls them through the test
listener, production traffic then moves to green, and ECS watches two alarms through an 8-minute bake time. This runbook
covers the two ways back. **Target: 10 minutes from detection to recovery** for a manual rollback.

Environment variables used below:

```bash
export AWS_PROFILE=<profile> AWS_REGION=eu-west-2
ENV=staging                      # or production
CLUSTER=homebuild-$ENV SERVICE=homebuild-$ENV-api
```

## 1. Is ECS already rolling back?

```bash
aws ecs describe-services --cluster $CLUSTER --services $SERVICE \
  --query "services[0].deployments[].[status,rolloutState,rolloutStateReason,taskDefinition]" --output table
aws ecs describe-service-deployments --service-deployment-arns \
  $(aws ecs list-service-deployments --cluster $CLUSTER --service $SERVICE --query "serviceDeployments[0].serviceDeploymentArn" --output text) \
  --query "serviceDeployments[0].[status,statusReason,rollback]"
```

- `ROLLBACK_IN_PROGRESS` or `ROLLBACK_SUCCESSFUL`: an alarm, the release check or the circuit breaker caught it. ECS sends
  production traffic back to blue on its own. Wait for `ROLLBACK_SUCCESSFUL`, note the time, and go to step 4.
- `IN_PROGRESS` during the bake time, and you can see the release is wrong: stop it, and ECS rolls back:

  ```bash
  aws ecs stop-service-deployment --service-deployment-arn <arn from above> --stop-type ROLLBACK
  ```

- `SUCCESSFUL` (the bake time is over; the release passed every alarm but is wrong): step 2.

## 2. Find the release to go back to

Every response carries `X-HomeBuild-Release` (the git SHA). Each deploy is a new task definition revision, so the
revisions before the running one hold the previous releases (`list-task-definitions` lists only ACTIVE revisions, and
CloudFormation deregisters each one it replaces, so ask for each revision by number):

```bash
curl -sI "$(scripts/stack-urls.sh $ENV | sed -n 's/^api=//p')/ready" | grep -i x-homebuild-release
RUNNING=$(aws ecs describe-services --cluster $CLUSTER --services $SERVICE --query "services[0].taskDefinition" --output text)
N=${RUNNING##*:}
for r in $((N-1)) $((N-2)) $((N-3)); do
  echo "$r: $(aws ecs describe-task-definition --task-definition homebuild-$ENV-api:$r \
    --query 'taskDefinition.containerDefinitions[0].image' --output text | sed 's/.*://')"
done
```

Pick the newest revision whose image tag is the release you want (`PREVIOUS=<revision>`).

## 3. Deploy it

**First, the alarms must read `OK`.** While the bad release serves traffic it keeps its alarm in `ALARM`, and a deployment
started then is rolled back by that same alarm, back to the bad release. Stop any load you control and wait (missing data
counts as not breaching):

```bash
aws cloudwatch describe-alarms --alarm-names homebuild-$ENV-api-p99-latency homebuild-$ENV-api-5xx-rate \
  --query "MetricAlarms[].[AlarmName,StateValue]" --output text
```

With real users the bad release keeps the alarm in `ALARM`. That case isn't rehearsed yet: turning the deployment alarms
off for the rollback is the likely answer, but `update-service --deployment-configuration` replaces the whole
configuration (bake time and strategy too), so test it on staging before relying on it.

That revision is INACTIVE (`update-service` refuses it: `TaskDefinition is inactive`), so register a copy of it as a new
revision, then deploy the copy:

```bash
aws ecs describe-task-definition --task-definition homebuild-$ENV-api:$PREVIOUS --query "taskDefinition.{family:family,
  taskRoleArn:taskRoleArn,executionRoleArn:executionRoleArn,networkMode:networkMode,containerDefinitions:containerDefinitions,
  requiresCompatibilities:requiresCompatibilities,cpu:cpu,memory:memory,runtimePlatform:runtimePlatform}" > previous.json
COPY=$(aws ecs register-task-definition --cli-input-json file://previous.json --query "taskDefinition.taskDefinitionArn" --output text)
rm previous.json
aws ecs update-service --cluster $CLUSTER --service $SERVICE --task-definition "$COPY"
```

This is a blue/green deployment like any other (release check, alarms, bake time), so it is safe while users are on the
site. Traffic is back on the previous release about 2 minutes after `update-service` (green starts, the release check
passes), and the deployment is `SUCCESSFUL` after the 8-minute bake. Follow it with step 1's commands
until `SUCCESSFUL`, and check the header again.

## 4. After any rollback

1. **The database.** Migrations ran before the release, and they stay. Every migration must work with the previous
   release (expand and contract, `docs/deploy.md`), so the old code runs on the new schema. Never run a migration's
   `Down` to roll back: if the schema itself is the problem, fix forward with a new migration.
2. **CloudFormation now differs from what runs.** The Compute stack still names the bad release's task definition until
   the next deploy. Revert the change on `main` (a PR) so the next pipeline run deploys the good release, and don't
   re-run the bad commit's pipeline. Until then, any failed Compute deploy makes CloudFormation roll the stack back to
   that template, and so to the bad release (this happened in the C13 rehearsal: an automatic rollback was followed by
   CloudFormation redeploying the release rolled back by hand an hour earlier).
3. **Record it:** the times (detected, rollback started, recovered), what caught it, and the commit, in the incident log.

## The web app

The web app is on Express Mode, which has no manual rollback command: its canary deployment rolls back on its own alarms.
To go back by hand, revert on `main` and let the pipeline deploy, or redeploy the previous image with
`scripts/deploy.sh $ENV <cognito-domain-prefix>` from the previous commit (`SKIP_PUSH=1`, its images are already in ECR).
