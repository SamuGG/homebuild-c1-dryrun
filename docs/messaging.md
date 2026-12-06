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
| `MilestoneCompleted` | Construction, where C7's dispatcher collects events | `construction.outbox_messages` |
| `DepositPaid` | Payments' webhook, in the transaction that confirms the reservation | `payments.outbox_messages` |
| `ReservationExpired` | Sales' expiry, `UPDATE … RETURNING` into the outbox in one statement | `sales.outbox_messages` |

Payloads are the `…Message` records in `HomeBuild.Messaging.Contracts`: plain values, the tenant, and the aggregate's version
where there is one. One relay per outbox (`OutboxRelay<TContext>`) publishes up to 50 rows per transaction with `FOR UPDATE
SKIP LOCKED`, sending `message_id` (the row's ID) and `type` as message attributes. Settings: `Messaging:TopicArn`,
`Messaging:RoleArn` (`homebuild-api-messaging`), `Messaging:PaymentsQueueUrl`; with no topic the API uses the in-memory bus,
which routes as the table above. Test hosts always use the in-memory bus and have the relays off unless a test turns them on.
