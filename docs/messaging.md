# Messaging

Events leave the API through `HomeBuild-Messaging` (`infra/src/Infra/MessagingStack.cs`): one SNS topic, `homebuild-events`, fanned out to one SQS queue per consumer. Subscriptions use raw message delivery and a filter policy on the `type` message attribute, so each queue receives only the events its consumer handles. Every queue has a `…-dlq` and moves a message there after five receives.

## Routing

| Event | Queues | Why |
| --- | --- | --- |
| `DepositPaid` | contracts | The contract pack is slow work that must not hold up the webhook |
| `MilestoneCompleted` | payments, notifications | Payments records the stage payment due (C7 Lab 5); the buyer is told |
| `ContractIssued`, `ReservationExpired` | notifications | The buyer is told |

Until Lab 6 nothing consumes `homebuild-notifications`: its messages expire after the 4-day retention.

## Roles

| Role | May |
| --- | --- |
| `homebuild-api-messaging` | publish to the topic; consume `homebuild-payments` |
| `homebuild-worker-contracts` | consume `homebuild-contracts`; read `homebuild-contracts-dlq`'s attributes; put `contracts/*` in the files bucket; publish to the topic |

Both are assumable by the account, because the API and the worker run on a developer's machine.

## Outbox and relay (C9 Lab 2)

| Event | Written by | Outbox table |
| --- | --- | --- |
| `MilestoneCompleted` | Construction, where `DomainEventOutbox` collects the aggregate's events | `construction.outbox_messages` |
| `DepositPaid` | Payments' webhook, in the transaction that confirms the reservation | `payments.outbox_messages` |
| `ReservationExpired` | Sales' expiry, `UPDATE … RETURNING` into the outbox in one statement | `sales.outbox_messages` |

Payloads are the `…Message` records in `HomeBuild.Messaging.Contracts`: plain values, the tenant, and the aggregate's version
where there is one. One relay per outbox (`OutboxRelay<TContext>`) publishes up to 50 rows per transaction with `FOR UPDATE
SKIP LOCKED`, sending `message_id` (the row's ID) and `type` as message attributes. Settings: `Messaging:TopicArn`,
`Messaging:RoleArn` (`homebuild-api-messaging`), `Messaging:PaymentsQueueUrl`; with no topic the API uses the in-memory bus,
which routes as the table above. Test hosts always use the in-memory bus and have the relays off unless a test turns them on.

## The worker host and the contract consumer (C9 Lab 3)

`HomeBuild.Messaging` holds what the API and the worker share: the outbox and relay, the publisher, the queue client (SQS or
in memory), the inbox and `QueueConsumer`. `HomeBuild.Workers` is a separate host with one `BackgroundService` per queue,
registered with `AddSingleton<IHostedService>` (not `AddHostedService`, which keeps one per type). It owns only the
`contracts` schema and never touches a module's tables.

`ContractConsumer` reads `homebuild-contracts` (`DepositPaid`):

1. writes the contract pack to `contracts/{tenantId}/{reservationId}.pdf` in C5's bucket (outside any transaction; a retry
   overwrites the same key);
2. in one transaction, with `app.tenant_id` set from the message: inserts `inbox_messages` (key: `message_id`, the outbox
   row's ID), the contract (one per reservation) and `ContractIssued` in `contracts.outbox_messages`; a duplicate hits a key
   and changes nothing;
3. deletes the message only after that commit.

`QueueConsumer` long-polls (20 s, up to 10 messages) into a bounded channel read by a fixed number of processors (4), so a
burst waits in the queue, not in memory or the connection pool. On shutdown it stops receiving, finishes in-flight messages
within the host's 30-second shutdown timeout, and releases buffered ones (visibility 0).

The worker's user-secrets: `ConnectionStrings:HomeBuild` (as `homebuild_app`), `Messaging:TopicArn`, `Messaging:RoleArn`
and `Contracts:RoleArn` (`homebuild-worker-contracts`), `Contracts:QueueUrl`, `Contracts:BucketName`. Run
`dotnet ef database update --project src/HomeBuild.Workers` with the owner's connection to create the schema.

## Scheduled work (C9 Lab 5)

`HomeBuild-Scheduling` adds the `homebuild-scheduled` queue (DLQ after 5 receives), the `homebuild` schedule group and the `homebuild-scheduler` role, which EventBridge Scheduler assumes to send to that queue and nowhere else. A schedule's SQS target can't set message attributes, so the type is in the body: `{"type":"ReservationExpiryDue","tenantId":…,"reservationId":…}`.

| Schedule | When | Handler (`ScheduledConsumer`, in the API) |
| --- | --- | --- |
| `reservation-{id}` (one-time, deletes itself) | the hold's end | expires the reservation if still held and due; `ReservationExpired` through Sales' outbox |
| `homebuild-reconcile-nightly` | 02:30 Europe/London | C8's Stripe comparison (last two days, summary logged); expires overdue held reservations whose schedule never fired |
| `homebuild-cleanup-hourly` | :05 every hour | idempotency keys older than 24 h; outbox rows published more than 7 days ago |

The API creates a reservation's schedule after the commit and deletes it after a payment or a cancellation commits, both on a best-effort basis: every handler reads current state, so a schedule that fires late, twice or after a payment changes nothing. API settings: `Scheduling:QueueUrl`, `Scheduling:QueueArn`, `Scheduling:SchedulerRoleArn` (user-secrets).

Pause the recurring schedules between labs: `aws scheduler update-schedule … --state DISABLED` (an unchanged `cdk deploy` doesn't re-enable them).

## Traces (C14 Lab 2)

A request, the relay's publish and every consumer's work are one trace. The context travels as a W3C `traceparent`:

1. `OutboxMessage.Create` stores the current one in the row's nullable `traceparent` column.
2. The relay's `publish {type}` span is a child of the stored context, whatever the batch's other rows belong to.
3. The publish span's own context goes out as the `traceparent` message attribute, next to `message_id` and `type`.
4. Each consumer's `process {type}` span is a child of that. An outbox row written by the consumer continues the trace.

The parent has usually finished long before its child starts: the gap between them is how long the row or the message
waited. Each span carries `messaging.message.id` and `homebuild.message.type`.

### Where a trace starts afresh

| Where | Why |
| --- | --- |
| A message with no `traceparent`, or a broken one | Telemetry never stops a message: it's processed in a new trace. Rows written by a version older than the column have none. |
| Scheduled work (`homebuild-scheduled`) | EventBridge Scheduler's SQS target can't set message attributes, and the schedule fires days after the request that created it. |
| The Stripe webhook | Stripe calls us without our context. Paying a deposit is two traces: one ends at Stripe Checkout, the other starts at the webhook. |

The notifications Lambda exports no spans, so a trace shows nothing for it. Each of its log lines holds
`trace {id}`: search its log group for the trace ID.
