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
