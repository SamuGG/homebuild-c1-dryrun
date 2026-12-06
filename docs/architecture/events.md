# Domain events (C7 Lab 5)

`BuildProgress` records `MilestoneCompleted(UnitId, Milestone, CompletedAt)`. `DomainEventDispatcher` (an EF Core
`SaveChangesInterceptor` and `IDbTransactionInterceptor` on `ConstructionDbContext`) collects events in `SavingChanges`,
dispatches them in `TransactionCommitted` (or `SavedChanges` when the save opened no transaction), and drops them in
`SaveChangesFailed` and `TransactionRolledBack`. Handlers run in process, in the request's scope, one after another.

| Handler | Module | Effect | Idempotent by |
| --- | --- | --- | --- |
| `UnlockExtrasOnRoof` | Extras (stub) | `ExtrasUnlocked` when the roof is on, in memory | one unlock per unit |
| `TellBuyerMilestoneCompleted` | Notifications (stub) | a buyer message in buyer words, in memory | one message per unit and milestone |

A handler that throws is logged (`Domain event handler {Handler} failed for {Event}`); the milestone stays committed, the
other handlers still run and the caller gets its 200. Nothing retries the failed reaction yet.

## The crash window

After-commit dispatch never reacts to a change that didn't happen, but it can lose a reaction to one that did. Everything
below is lost if the process stops (crash, deploy, pod eviction, `kill -9`) at that point; nothing records that it's owed.

| Where the process stops | Committed | Lost |
| --- | --- | --- |
| After the Construction commit, before dispatch starts | the milestone | every reaction: no stage payment, no extras unlock, no buyer message |
| Inside the Payments handler, before its own `SaveChanges` commits | the milestone | the stage payment, and the extras unlock and message after it |
| After the Payments commit, before Extras runs | milestone, stage payment | the extras unlock and the buyer message |
| After Extras, before Notifications | milestone, stage payment, extras unlock (in memory: lost anyway on restart) | the buyer message |
| After Notifications | everything | the in-memory stubs' state (extras, messages) on restart, until C10 stores them |
| A handler throws (no crash) | the milestone, and every handler that succeeded | that handler's reaction; it's logged, never retried |

The events themselves exist only in memory between `SavingChanges` and dispatch, so there is nothing to replay from. C9's
transactional outbox closes the window: the event is written in the same transaction as the milestone and delivered (and
retried) from there, which is why every handler is idempotent now.

## What the outbox closes (C9 Lab 2)

`MilestoneCompleted` is written to `construction.outbox_messages` in the milestone's own transaction (the dispatcher adds the
row while it collects the event), published by the relay, and consumed by Payments from `homebuild-payments`
(`Messaging/PaymentsConsumer`), which replaced `RecordStagePaymentOnMilestoneCompleted`. Extras and Notifications stay in
process until their consumers arrive (Notifications in C9 Lab 6, Extras in C10).

| Where the process stops | Before C9 | Now |
| --- | --- | --- |
| After the Construction commit, before dispatch starts | every reaction lost | stage payment: **closed**, the outbox row committed with the milestone and the relay publishes it after a restart. Extras unlock and buyer message: still lost |
| Inside the Payments handler, before its commit | stage payment lost | **closed**: the message isn't deleted until the consumer's work commits, so it reappears and is processed again |
| After the Payments commit, before Extras | extras and message lost | unchanged for Extras and Notifications (in process) |
| After Extras, before Notifications | message lost | unchanged until C9 Lab 6 |
| A handler throws (no crash) | that reaction lost | Payments: **closed**, the message reappears; in-process handlers: logged, never retried |
| The relay stops after publishing, before marking | (no relay) | the batch rolls back and is published again: a duplicate under the same `message_id`, never a loss |

`DepositPaid` (webhook, `payments.outbox_messages`) and `ReservationExpired` (expiry, `sales.outbox_messages`) are written
the same way; their consumers come in Lab 3 and Lab 6.
