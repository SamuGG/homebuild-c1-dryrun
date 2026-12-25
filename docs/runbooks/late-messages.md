# Messages are waiting too long

**Alarms:** `homebuild-<env>-late-messages`: a message has been in a queue for over 90 seconds, so it has failed about four times.
`homebuild-<env>-late-outbox`: an event has waited over a minute to be published, so it isn't in any queue yet.

**What it means for a buyer:** they did something, saw it accepted, and nothing follows: no contract after a deposit, no payment
request after a stage. Nothing is lost.

```bash
export AWS_PROFILE=<profile> AWS_REGION=eu-west-2
ENV=staging
```

For production, set `ENV=production`.

## 1. Which one?

```bash
aws cloudwatch describe-alarms --alarm-name-prefix homebuild-$ENV-late --query "MetricAlarms[].[AlarmName,StateValue]" --output text
```

## 2a. `late-messages`: a consumer is failing

Find the queue:

```bash
for q in contracts payments extras scheduled; do
  echo "$q $(aws sqs get-queue-attributes --queue-url "$(aws sqs get-queue-url --queue-name homebuild-$ENV-$q --query QueueUrl --output text)" \
    --attribute-names ApproximateNumberOfMessages ApproximateNumberOfMessagesNotVisible --query "Attributes.[ApproximateNumberOfMessages,ApproximateNumberOfMessagesNotVisible]" --output text)"
done
```

The second number counts messages between two attempts. Then open [dead-letters.md](dead-letters.md): run its
first block, set `QUEUE` to this queue, and follow it from step 2. The logs, the roles and the fix are the same.

Expect to send messages back. A message has its last attempt about two and a half minutes after its first, so by the time this
email arrives the oldest have used all five, and they reach the dead-letter queue even after the fix.

## 2b. `late-outbox`: events can't be published

Which module's?

```bash
aws cloudwatch describe-alarm-contributors --alarm-name homebuild-$ENV-late-outbox --query "AlarmContributors[].ContributorAttributes" --output text
```

For `contracts` the outbox is the worker's: use `homebuild-$ENV-workers` and `homebuild-$ENV-worker-contracts` below. For any other
it's the API's:

```bash
aws logs filter-log-events --log-group-name /ecs/homebuild-$ENV-api --start-time $(( ($(date +%s) - 600) * 1000 )) \
  --filter-pattern '"Outbox relay"' --query "events[-1].message" --output text
```

`AuthorizationError`, `not authorized to perform: SNS:Publish`: look for a policy that shouldn't be there, and remove it.

```bash
aws iam list-role-policies --role-name homebuild-$ENV-api-messaging
aws iam get-role-policy --role-name homebuild-$ENV-api-messaging --policy-name "<name>"
```

CDK's own policy has `DefaultPolicy` in its name. AWS can take about a minute to apply a change.

The relay publishes what waited by itself, in order. Nothing has to be sent again.

## 3. It's over when

- both alarms are back to `OK`, and
- [dead-letters.md](dead-letters.md), step 1, prints 0 for every queue, and again three minutes later, and
- every paid deposit has a contract.
