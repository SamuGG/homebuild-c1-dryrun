# Performance: the public catalogue

## The target

On launch evening 500 people browse one builder's homes, and each opens a page every 10 seconds: **50 pages a second**.

A page is several API calls, counted from the web app's traces for a builder with ten developments of 250 homes:

| Page | API calls | SQL queries | JSON |
| --- | --- | --- | --- |
| The list of developments | 11: the list, then every development's units, to count the available ones | 32 | 296 KB |
| One development | 2: the development, then its units | 4 | 30 KB |
| Half and half | 6.5 | 18 | 163 KB |

So launch evening is **325 API calls a second**. The promise is **p95 under 300 ms for each call, and under 1% errors**: a page
waits for two calls one after the other, so its data arrives within about 0.6 s, which still feels immediate.

## Run a measurement

Plug the Mac in, close what you don't need and leave it alone. The runs need the AppHost's PostgreSQL, seeded:

```bash
dotnet aspire run    # once, until the API is healthy; then stop it. PostgreSQL keeps running
dotnet run -c Release --project tools/HomeBuild.Seed -- "<owner connection>"    # docs/testing.md; deletes every reservation
```

Then one command builds the deployed image, starts it, warms it up and measures:

```bash
perf/measure.sh                        # three 2-minute runs at the comparison rate, about 11 minutes
perf/measure.sh knee 16 18 20 22       # one minute at each rate
```

- **The container has staging's CPU (0.5) and 768 MB**, without staging's agent beside it or the cost of exporting traces, and
  its database is on the same Mac. Compare these numbers with each other, not with staging.
- **`tools/LoadRunner` is an open model:** pages leave on time whether or not earlier ones were answered, and latency counts from
  the planned time. It reports how late it was itself; over 20 ms, the numbers are about the runner.
- **An empty answer is an error.** Without the right `X-Tenant-Id` the API answers 200, quickly, with nothing.
- **The warm-up takes four minutes and climbs.** In a cold container's first minute, 13 calls a second use the whole half CPU,
  about eight times the CPU per call of a warm one. Sent the full rate too early, it never catches up.

## The knee: 20 pages a second

One minute at each rate, warm, on 25 December 2026 (M1 Pro, `d95939e`):

| Pages/s | API calls/s | p50 | p95 | p99 | Errors | CPU (limit 50%) |
| --- | --- | --- | --- | --- | --- | --- |
| 10 | 65 | 45 ms | 114 ms | 118 ms | 0 | 29% |
| 12 | 78 | 40 ms | 102 ms | 111 ms | 0 | 34% |
| 14 | 91 | 41 ms | 65 ms | 94 ms | 0 | 36% |
| 16 | 104 | 40 ms | 70 ms | 101 ms | 0 | 39% |
| 18 | 117 | 40 ms | 72 ms | 96 ms | 0 | 44% |
| 20 | 130 | 39 ms | 75 ms | 92 ms | 0 | 46% |
| 22 | 143 | 5,632 ms | 15,600 ms | 21,292 ms | 35.5% | 47% |

```mermaid
xychart
  title "p95 of an API call against the rate, one container at 0.5 CPU"
  x-axis "Pages a second" [10, 12, 14, 16, 18, 20, 22]
  y-axis "p95 (ms)" 0 --> 16000
  line [114, 102, 65, 70, 72, 75, 15600]
```

It's a cliff, not a slope, and the API doesn't come back from it. Requests queue, each holds a database connection, and the API's
pool (100) is as large as PostgreSQL's whole limit (100, less the reserved ones). Connections are refused, EF Core retries them,
and the extra work deepens the queue until the container reaches its memory limit and is killed (exit code 137).

**Launch evening needs three containers** (50 / 20 = 2.5), already warm, and it leaves little room: at 16.7 pages/s each they'd run
at about 80% of their CPU. Three pools of 100 connections also need more than one PostgreSQL with a limit of 100.

## Baseline: 18 pages a second

The comparison rate for every later change, a little below the knee. Two minutes each:

| Run | p50 | p95 | p99 | Whole page p95 | Errors | CPU | Memory |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 40 ms | 68 ms | 97 ms | 82 ms | 0 | 43% | 185 MiB |
| 2 | 39 ms | 67 ms | 94 ms | 85 ms | 0 | 42% | 189 MiB |
| 3 | 40 ms | 72 ms | 103 ms | 89 ms | 0 | 43% | 192 MiB |

**The noise is 5 ms of p95 and 1 point of CPU.** A smaller difference isn't a result. Below the knee CPU is the better measure:
it says how far away the cliff is, while p95 hardly moves until it's too late.

## Why the model is open

The same load, 8 pages a second for 30 seconds, with the API frozen for five of them (`docker pause`, no CPU limit):

| Model | p50 | p95 | p99 |
| --- | --- | --- | --- |
| Closed: wait for each page (`--closed`) | 26 ms | 46 ms | 59 ms |
| Open: pages leave on time | 31 ms | 362 ms | 3,363 ms |

The closed runner stopped sending during the freeze, so it recorded one slow page and missed the 40 visitors who were waiting.

## Where a request spends its time

### The guesses, written on 25 December 2026 before any profile

For one call to a development's units (`GET /v1/developments/{id}/units`, 250 homes, 30 KB), as shares of the API's CPU:

1. **Entity Framework turning rows into tracked objects: 45%.** 250 units with a JSON column and 250 statuses, read only to be
   copied into the answer, and nothing asks it not to track them.
2. **Reading rows from PostgreSQL (Npgsql): 25%.** Three queries, one of them with 250 IDs in it.
3. **Writing JSON: 15%.** 30 KB for each call.