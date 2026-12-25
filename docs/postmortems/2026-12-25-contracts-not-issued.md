# Contracts not issued on staging, 25 December 2026

A planned game day (C14 Lab 5). Times are UTC.

## Impact

For 11 minutes, from the first failed contract at 10:12:29 to the last late one at 10:23:35, some buyers who had paid were waiting
for a contract. The permission itself was missing for 8 min 24 s. **8 of the 20 deposits paid between 10:04 and 10:23 were affected.** The
longest wait was 8 min 12 s, against about a second normally. Every buyer has exactly one contract now, and no payment was lost
or taken twice. A buyer saw the reservation confirmed, and nothing said that the contract was late.

## Timeline

| Time | What happened | Source |
| --- | --- | --- |
| 10:11:29 | The last contract before the failure | Worker log: `Contract issued` |
| 10:11:49 | An inline policy denies the worker `s3:PutObject` on contracts | CloudTrail: `PutRolePolicy` `1a9ff09e` |
| 10:12:29 | The first deposit fails, `explicit deny in an identity-based policy` | Trace `1d7c9fcd6887890c6b21a0b4db575b00`, worker log `receive 1` |
| 10:14:59 | That message fails its fifth and last attempt | Worker log: `receive 5` |
| 10:15 | The oldest message in the queue is 109 s old. Nothing watches this | Metric: `ApproximateAgeOfOldestMessage` |
| 10:20:13 | The policy is removed | CloudTrail: `DeleteRolePolicy` `6ff39b6c` |
| 10:20:29 | The first contract after the fix | Worker log: `Contract issued` |
| 10:20:34 | The dead-letter alarm fires and emails | Alarm history: `homebuild-staging-dead-letters` |
| 10:20:39 to 10:20:59 | Six of the eight late contracts are issued: four sent back from the dead-letter queue, two on their next attempt | Worker log: `Contract issued` |
| 10:22:26 | The seventh, sent back a second time | Worker log: `Contract issued` |
| 10:23:35 | **Service restored:** the eighth, sent back a third time | Worker log: `Contract issued` |

The failure was noticed at 10:19:45, 49 seconds before the alarm, by comparing paid deposits with contracts. No telemetry
recorded that, so it isn't in the table. The alarm was predicted 7 min 50 s after the first failure, and came after 8 min 5 s.

## Contributing factors

- **The first signal is the last step.** A failing message is tried five times in 150 seconds, then stays hidden for another 160 before
  it counts as given up, and only then can the alarm see it. The retries, which protect buyers from short faults, hide long ones.
- **The alarm itself is slow.** Nearly three of the eight minutes passed between the dead-letter queue and the email, because
  queue metrics arrive late. The new alarm has the same delay: its line is 90 seconds, and it fired after 282.
- **Every early sign was there and unwatched:** the queue's age, a warning for each failed attempt, a failed span in each trace.
- **A role's policy can change outside a deployment**, and nothing compares it with what the stack created.
- **"Sent back" looked like "finished".** Two messages had failed their last attempt just before the fix. They were hidden for 160
  seconds and reached the dead-letter queue after it had been emptied. Every queue the runbook reads printed 0 meanwhile.

## What went well

- The worker's log named the denied action and the kind of policy, so finding the cause took 20 seconds.
- Issuing a contract is safe to repeat: messages were sent back three times, and no buyer has two contracts.
- Counting contracts against deposits, not errors, showed that two buyers were still waiting.

## Actions

| Action | Would have changed | Owner | Due | State |
| --- | --- | --- | --- | --- |
| Alarm on a message waiting over 90 seconds, `late-messages`, with its runbook | The email 3 min 23 s sooner. Measured by repeating the failure at 10:33: 4 min 42 s after the first failed contract, against 8 min 5 s (alarm history: `homebuild-staging-late-messages`, 10:39:11) | HomeBuild maintainer | 2026-12-25 | Done, in the same pull request as this page |
| Runbook: look again three minutes after sending messages back | Up to a minute and a half at the end, and the risk of closing too early | HomeBuild maintainer | 2026-12-25 | Done, same pull request |
| Alarm on an event waiting over a minute to be published, `late-outbox` | Nothing here. It covers the failure tried next, which no alarm saw | HomeBuild maintainer | 2026-12-25 | Done, same pull request |
| Tell the buyer when a contract is late | The buyer's side of the wait | HomeBuild maintainer | 2027-01-31 | Open |
| Compare deployed roles with their stacks (`cdk drift`) on a schedule | Would name the cause sooner | HomeBuild maintainer | 2027-01-31 | Open |
