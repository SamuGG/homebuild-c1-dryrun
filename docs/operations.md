# Operations

How to see what a deployed HomeBuild is doing, and what seeing it costs.

## Where the telemetry goes

| Signal | Path | Where to look |
| --- | --- | --- |
| Traces | app → OTLP on `localhost:4317` → CloudWatch agent (a second container in each task) → X-Ray's OTLP endpoint | CloudWatch, Transaction Search; the spans are also log events in the `aws/spans` log group |
| Metrics | the same agent → CloudWatch's OTLP endpoint | CloudWatch, Query Studio (PromQL) |
| Logs | app console, one JSON object per line → `awslogs` | log groups `/ecs/homebuild-{env}-{api,web,workers}` |

The apps know only OpenTelemetry. The agent signs the requests with the task's role, which may send traces and metrics and
nothing else. If it stops, the app keeps serving, ECS restarts it, and the telemetry of the gap is lost.

Logs aren't exported over OpenTelemetry (`Telemetry__ExportLogs=false`): they're in CloudWatch already, and every line would
be paid for twice.

## From an error to its trace

Every problem response has a `traceId` such as `00-<32 characters>-<16 characters>-03`. The 32 characters are the trace ID:
search for them in Transaction Search. Every log line written during a request holds the same ID.
The last two digits say whether the trace was kept: `-03` (or `-01`) was, `-02` (or `-00`) wasn't, so only its logs exist.

One trace's log lines across the apps, in Logs Insights (select the `api` and `workers` log groups):

```
fields @timestamp, @log, LogLevel, Category, Message
| filter @message like "<trace ID>"
| sort @timestamp asc
```

## Metrics

Metrics sent over OpenTelemetry aren't in `aws cloudwatch list-metrics` or its console lists. Read them in Query Studio with
PromQL, for example `{"homebuild.outbox.oldest_unpublished.age"}`.

## Sampling

`Telemetry__SampleRatio` is the share of new traces an app records, set per environment in `HomeBuildEnvironment.cs`. A
request that arrives with a trace context follows its caller's decision, so a trace is always whole or absent.

| Environment | Ratio | Why |
| --- | --- | --- |
| dev | 1 | The dashboard is free |
| staging | 1 | A few test requests, and each one may be the one you're looking for |
| production | 0.1 | Most successful requests look the same; one in ten shows what's slow |

The price of 0.1 is that nine failures in ten have no trace. The decision is made when a trace starts, before anyone knows it
will fail (head sampling). To count on seeing at least one of a kind of error (95%), it has to happen 29 times:
1 − 0.9²⁹ = 95.3%. The logs and metrics aren't sampled, so the error itself is never missed. Keeping every failed trace needs
tail sampling: a collector that holds each trace until it ends, which is one more service to run.

## Quiet when idle

The relays read their outboxes every second, the consumers long-poll their queues, and the readiness checks run every ten
seconds. Each look starts inside a span named `poll …`, which the sampler (`QuietPolls`) drops with everything in it. Work that
a poll finds belongs to its message's trace and is recorded. Entity Framework's SQL log is off for the same reason: the
statements are on the spans.
