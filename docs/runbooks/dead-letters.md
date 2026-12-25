# A message gave up

**Alarm:** `homebuild-<env>-dead-letters`: at least one message is in a dead-letter queue. A message goes there after five failed
attempts, and nothing tries it again until you do.

**What it means for a buyer:** something they were promised won't happen. Which thing depends on the queue:

| Queue | What the buyer is missing |
| --- | --- |
| `contracts` | They paid the deposit and have no contract |
| `payments` | A stage payment that's due was never recorded, so nobody asks for it |
| `extras` | Their extras never unlocked after a milestone |
| `notifications` | A message about any of these |
| `scheduled` | A reservation that should have expired, or a snag reminder |

```bash
export AWS_PROFILE=<profile> AWS_REGION=eu-west-2
ENV=staging
url() { aws sqs get-queue-url --queue-name homebuild-$ENV-$1 --query QueueUrl --output text; }
arn() { aws sqs get-queue-attributes --queue-url "$(url $1)" --attribute-names QueueArn --query Attributes.QueueArn --output text; }
```

For production, set `ENV=production`.

## 1. Which queue?

The alarm adds the queues up, so ask each one:

```bash
for q in contracts payments extras notifications scheduled; do
  echo "$q $(aws sqs get-queue-attributes --queue-url "$(url $q-dlq)" --attribute-names ApproximateNumberOfMessages \
    --query Attributes.ApproximateNumberOfMessages --output text)"
done
```

Set `QUEUE` to the one that isn't 0, and look at one message without removing it. It's hidden for ten seconds, then comes back:

```bash
QUEUE=contracts
aws sqs receive-message --queue-url "$(url $QUEUE-dlq)" --visibility-timeout 10 --message-attribute-names All \
  --query "Messages[0].[Body,MessageAttributes.type.StringValue,MessageAttributes.traceparent.StringValue]"
```

## 2. Why did it fail?

The consumer logged every attempt. Where, and which role it uses, depends on the queue:

| Queue | `LOGS` | `ROLE` |
| --- | --- | --- |
| `contracts` | `/ecs/homebuild-$ENV-workers` | `homebuild-$ENV-worker-contracts` |
| `payments`, `extras`, `scheduled` | `/ecs/homebuild-$ENV-api` | `homebuild-$ENV-api-messaging` |
| `notifications` | `/aws/lambda/homebuild-$ENV-notifications` | the last part of what this prints, after `role/`: `aws lambda get-function-configuration --function-name homebuild-$ENV-notifications --query Role --output text` |

```bash
LOGS=/ecs/homebuild-$ENV-workers
ROLE=homebuild-$ENV-worker-contracts
aws logs filter-log-events --log-group-name $LOGS --start-time $(( ($(date +%s) - 3600) * 1000 )) \
  --filter-pattern '?"Processing message" ?"can never succeed" ?"failed, trace"' --query "events[-5:].message" --output text
```

| The log says | It means | Do |
| --- | --- | --- |
| `Processing message … failed` (the Lambda: `Message … failed, trace …`), with an exception | Something the consumer needs refused or didn't answer | Fix that first (below), then step 3 |
| `can never succeed` | The message itself is wrong, and sending it back fails again | Step 4 |

`AccessDenied`: the consumer's role lost a permission. Look for a policy that shouldn't be there:

```bash
aws iam list-role-policies --role-name $ROLE
aws iam get-role-policy --role-name $ROLE --policy-name "<name>"
```

CDK's own policy has `DefaultPolicy` in its name. A deny in any other is the cause: remove it with
`aws iam delete-role-policy`, and the same two options. AWS can take about a minute to apply it.

## 3. Send them back

Only once the cause is fixed, or they'll fail again. Sending back is safe even when a message was half done: every consumer
checks whether it has already acted, and a contract's file is written under the same name.

```bash
aws sqs start-message-move-task --source-arn "$(arn $QUEUE-dlq)"
aws sqs list-message-move-tasks --source-arn "$(arn $QUEUE-dlq)" --query "Results[0].[Status,ApproximateNumberOfMessagesMoved]" --output text
```

**Then look again three minutes later, and send back what's there.** A message whose fifth attempt failed just before the fix
stays hidden for 160 seconds, then goes to the dead-letter queue without another try. Meanwhile step 1 prints 0, and it looks
as if it were over.

## 4. A message that can never succeed

Read its body (step 1) and find out what the buyer should have had. Do that by hand if it was real, then delete the message:
receive it again with `--visibility-timeout 60`, and use its receipt handle at once.

```bash
aws sqs receive-message --queue-url "$(url $QUEUE-dlq)" --visibility-timeout 60 --query "Messages[0].ReceiptHandle" --output text
aws sqs delete-message --queue-url "$(url $QUEUE-dlq)" --receipt-handle "<handle>"
```

## 5. It's over when

- step 1 prints 0 for every queue, and stays there for ten minutes, and
- for `contracts`, every paid deposit has a contract: the worker logged `Contract issued` or `Duplicate message` for each
  message you sent back.

The errors stopping isn't enough: a message in a dead-letter queue causes no more errors, and its buyer is still waiting.
