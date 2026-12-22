# Rolling back the API

The API deploys blue/green (ADR-0020): each release starts as green tasks, the release check calls them through the test
listener, production traffic then moves to green, and ECS watches two alarms through a 3-minute bake time. This runbook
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

Every response carries `X-HomeBuild-Release` (the git SHA). The previous task definition revision runs the previous
release:

```bash
curl -sI "$(scripts/stack-urls.sh $ENV | sed -n 's/^api=//p')/ready" | grep -i x-homebuild-release
aws ecs list-task-definitions --family-prefix homebuild-$ENV-api --sort DESC --max-items 3 --query "taskDefinitionArns"
```

Pick the newest revision older than the one running, and check its image tag is the release you want:

```bash
aws ecs describe-task-definition --task-definition <family:revision> --query "taskDefinition.containerDefinitions[0].image"
```

## 3. Deploy it

```bash
aws ecs update-service --cluster $CLUSTER --service $SERVICE --task-definition <family:revision>
```

This is a blue/green deployment like any other (release check, alarms, bake time), so it is safe while users are on the
site. It takes about as long as the green tasks need to start, plus the 3-minute bake. Follow it with step 1's commands
until `SUCCESSFUL`, and check the header again.

## 4. After any rollback

1. **The database.** Migrations ran before the release, and they stay. Every migration must work with the previous
   release (expand and contract, `docs/deploy.md`), so the old code runs on the new schema. Never run a migration's
   `Down` to roll back: if the schema itself is the problem, fix forward with a new migration.
2. **CloudFormation now differs from what runs.** The Compute stack still names the bad release's task definition until
   the next deploy. Revert the change on `main` (a PR) so the next pipeline run deploys the good release, and don't
   re-run the bad commit's pipeline.
3. **Record it:** the times (detected, rollback started, recovered), what caught it, and the commit, in the incident log.

## The web app

The web app is on Express Mode, which has no manual rollback command: its canary deployment rolls back on its own alarms.
To go back by hand, revert on `main` and let the pipeline deploy, or redeploy the previous image with
`scripts/deploy.sh $ENV <cognito-domain-prefix>` from the previous commit (`SKIP_PUSH=1`, its images are already in ECR).
