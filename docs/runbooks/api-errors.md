# The API is returning errors

**Alarm:** `homebuild-<env>-api-5xx-rate`: more than 5% of a minute's requests failed, with at least 10 requests.

**What it means for a buyer:** pages don't load, or a reservation or a payment fails when they press the button. Money already
taken is safe: Stripe keeps retrying its webhook for days.

```bash
export AWS_PROFILE=<profile> AWS_REGION=eu-west-2
ENV=staging
CLUSTER=homebuild-$ENV SERVICE=homebuild-$ENV-api
API=$(scripts/stack-urls.sh $ENV | sed -n 's/^api=//p')
```

For production, set `ENV=production`.

## 1. Confirm it

```bash
curl -s -m 20 -w '\n%{http_code}\n' "$API/v1/developments?pageSize=1" -H "X-Tenant-Id: 0199a4f0-0000-7000-8003-000000000001"
curl -s -m 20 -w '\n%{http_code}\n' "$API/ready"
```

| You see | It means | Go to |
| --- | --- | --- |
| 200 and 200 | It's over, or only some requests fail | 3, then watch the alarm |
| A 500, or no answer at all (`000`), and `/ready` says 503 and names a check as `Unhealthy` | The API runs and something it needs doesn't answer | 2b |
| 502, 503 or 504 with no JSON | No API task is answering the load balancer | 2a, then 2b |

## 2. Restore service

### a. Did a deployment just happen?

```bash
aws ecs describe-services --cluster $CLUSTER --services $SERVICE \
  --query "services[0].[runningCount,desiredCount,deployments[].[status,createdAt,rolloutState],events[:5].[createdAt,message]]"
```

If the errors began with a deployment, follow [rollback.md](rollback.md). ECS may be rolling back already.

### b. Can the API reach its database?

`"database": "Unhealthy"` in `/ready`, or `NpgsqlException` in the logs (step 3), says it can't.

```bash
aws rds describe-db-instances --query "DBInstances[?contains(DBInstanceIdentifier,'homebuild-$ENV')].[DBInstanceIdentifier,DBInstanceStatus]" --output text
APP=$(aws ec2 describe-security-groups --filters Name=group-name,Values=homebuild-$ENV-app --query "SecurityGroups[0].GroupId" --output text)
DB=$(aws ec2 describe-security-groups --filters Name=group-name,Values=homebuild-$ENV-database --query "SecurityGroups[0].GroupId" --output text)
aws ec2 describe-security-group-rules --filters Name=group-id,Values=$DB \
  --query 'SecurityGroupRules[].[SecurityGroupRuleId,FromPort,ReferencedGroupInfo.GroupId,Description]' --output text
echo "the apps' group is $APP"
```

- The database isn't `available`: wait for it, or restore it.
- No line of the list ends in the apps' group and `App tasks`: the rule that lets the apps in is gone. Put it back:

  ```bash
  aws ec2 authorize-security-group-ingress --group-id $DB --ip-permissions \
    "IpProtocol=tcp,FromPort=5432,ToPort=5432,UserIdGroupPairs=[{GroupId=$APP,Description=App tasks}]"
  ```

The API reconnects by itself, within seconds. Give it a minute before restarting anything. ECS replaces its task every couple
of minutes while the database is away, so "unhealthy" events in 2a are the effect here, not the cause.

## 3. Find the cause

The newest errors, with their trace IDs:

```bash
aws logs filter-log-events --log-group-name /ecs/homebuild-$ENV-api --start-time $(( ($(date +%s) - 900) * 1000 )) \
  --filter-pattern '{ $.LogLevel = "Error" }' --query "events[-5:].message" --output text
```

Take a `TraceId`, open it in CloudWatch's Transaction Search, and look for the first span that failed ([operations.md](../operations.md)).
If a rule or a permission was changed, CloudTrail's event history says when.

## 4. It's over when

- step 1 answers 200 twice, and
- the alarm is back to `OK` (you get a second email), and
- the outbox has drained: `{"homebuild.outbox.oldest_unpublished.age"}` in CloudWatch's Query Studio is close to 0 for every
  module. What a buyer did waits there until it's published, and
- no message gave up meanwhile: [dead-letters.md](dead-letters.md), step 1, prints 0 for every queue.

```bash
aws cloudwatch describe-alarms --alarm-names homebuild-$ENV-api-5xx-rate --query "MetricAlarms[0].[StateValue,StateUpdatedTimestamp]" --output text
```
