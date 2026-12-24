# Domain events

`BuildProgress` records `MilestoneCompleted` when a milestone completes. `DomainEventOutbox`, an EF Core
`SaveChangesInterceptor` on `ConstructionDbContext`, writes it to `construction.outbox_messages` in `SavingChanges`, so the
row is part of the milestone's own transaction: the message exists if, and only if, the change commits.

The relay publishes the row to SNS, and each module that reacts reads its own queue (routing in `docs/messaging.md`):

| Consumer | Effect | Idempotent by |
| --- | --- | --- |
| `PaymentsConsumer` | the stage payment due | the unique (unit, milestone) key |
| `ExtrasConsumer` | opens and closes extras; `ExtrasUnlocked` when some open | the inbox key, and the progress version |
| the notifications Lambda | the buyer's notification | the message ID as the object's key |

Nothing reacts in process, so nothing is lost when the process stops:

| Where it stops | What happens |
| --- | --- |
| After the commit, before the relay publishes | the relay publishes the row after a restart |
| After publishing, before marking the row | the batch rolls back and is published again: a duplicate under the same `message_id`, never a loss |
| In a consumer, before its work commits | the message isn't deleted, so it reappears and is processed again |

`DepositPaid` (`payments.outbox_messages`) and `ReservationExpired` (`sales.outbox_messages`) aren't domain events: the
webhook and the expiry write their outbox rows directly, in the same transaction as the change.
