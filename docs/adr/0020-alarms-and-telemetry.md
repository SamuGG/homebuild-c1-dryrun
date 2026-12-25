# ADR-0020: What may email a person, and what telemetry production keeps

Status: accepted (C14 Lab 4, 2026-12-24; two alarms added in Lab 5, 2026-12-25)

## Context

Staging and production send traces and metrics to CloudWatch (C14 Lab 3). One person reads the emails, so each one that
needs nothing done makes the next easier to ignore. Every signal kept also costs money, and some of it describes buyers.

## Decision

**An alarm may email only if** a buyer is affected, or soon will be; there is something to do now; and a runbook says what.
Anything else is a chart or a log line.

| Signal | Emails? | Why |
| --- | --- | --- |
| Failed requests, over 5% of a minute's | Yes, when it fires and when it clears | Buyers see errors now. The same alarm rolls back a bad release |
| A message in a dead-letter queue | Yes, when it fires and when it clears | A buyer is waiting for something that will never happen |
| A message waiting over 90 seconds for one of our own consumers (all queues but `notifications`, which Lambda reads) | Yes, when it fires and when it clears | Something it needs is failing. It says so minutes before the dead-letter alarm |
| An event unpublished for over a minute | Yes, when it fires and when it clears | What buyers do has no effect, and no request or queue shows it |
| API latency (p99) | No, it only rolls back a release | One slow minute at low traffic says little about buyers |
| CPU, memory, task restarts | No | They're causes. If buyers are hurt, one of the first four fires |

**What production keeps:**

| Telemetry | Kept | Why |
| --- | --- | --- |
| Traces | 10% of requests, 7 days | One in ten explains a fault that repeats. The trace ID's last digits say whether a trace was kept (`docs/operations.md`) |
| Metrics | All | They're totals, so they cost the same at any traffic. No IDs as labels |
| Logs | Every line, with its trace ID | A failure that happened once is still explained when its trace wasn't kept |

## Consequences

- The last two alarms came from the game day (Lab 5): the dead-letter alarm alone took eight minutes, and without a right to
  publish nothing fired at all.
- **The outbox alarm is silent when its metric is missing**, for example when the relay is switched off or the agent has
  stopped. It reads what's reported, and nothing reported looks like nothing waiting.
- **`late-messages` may miss a single failing message.** AWS documents that a message received three times or more can be left
  out of a queue's age. It fired on staging with one deposit a minute; one deposit alone wasn't tried. The dead-letter alarm
  still catches it.
- **A quiet outage can go unnoticed.** The error alarm needs 10 requests in a minute. In the test on staging, callers that wait
  for a timeout sent so few that the web app's health check made up most of the count.
- A request its caller gives up on isn't a 5xx, so the percentage understates a slow failure.
- One minute over the line is enough to send an email. That's right for stopping a release and jumpy for a person; if it
  cries wolf, the email gets its own alarm over several minutes and the rollback keeps this one.
- An error in production has a trace one time in ten. Keeping every failed trace needs a collector that decides after the
  request ends (tail sampling), which isn't worth running at this size.
