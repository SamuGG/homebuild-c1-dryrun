# Performance: the public catalogue

## The target

On launch evening 500 people browse one builder's homes, and each opens a page every 10 seconds: **50 pages a second**.

A page is several API calls, counted from the web app's traces for a builder with ten developments of 250 homes:

| Page | API calls | SQL queries | JSON |
| --- | --- | --- | --- |
| The list of developments (before change C, below) | 11: the list, then every development's units, to count the available ones | 32 | 296 KB |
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

## The knee: 20 pages a second, before any change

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

### What the profile showed

Release build as a process on the Mac (10 CPUs, `CI` environment), at 18 pages/s. **The shape is CPU and memory, not waiting:** 0.55
of a CPU, 13 pool threads, a queue near 0. It allocates 170 MB a second: **1.45 MB for each call, 9.4 MB for each page**. That's three
collections a second, which pause the API for 2.5% of the time.

A page's first cost is its number of calls: the list makes 11 to show ten numbers. Under the units endpoint:

| | Kind | CPU | Memory | Where |
| --- | --- | --- | --- | --- |
| 1 | Entity Framework: turning rows into tracked objects | 42% | 37% | `ListUnits`: `db.Units.Where(…).ToListAsync()`. The shaper 26%, the JSON column 9%, tracking 7% |
| 2 | Database: Npgsql sending queries and reading rows | 19% | 26% | The same query. It reads every column, `search_vector` too, which nothing here uses |
| 3 | Entity Framework: the rest of a query | 16% | 21% | Three queries a call; the third sends 250 IDs back (`UnitAvailability.StatusesAsync`) |

Then buffering rows for `EnableRetryOnFailure` 6%, the runtime 6%, ASP.NET Core 5%, our own code 3%, telemetry 2% and JSON 2%.

By type, the bytes are strings (13%), the parts of search vectors (`WordEntryPos[]`, `List<WordEntryPos>`, `Lexeme[]`: 13%), `Int32[]`
(4%), tracking entries (`InternalEntityEntry`: 4%) and the units themselves (3%); the rest is hundreds of small types. `dotnet-trace`'s
own library added them up, because the viewer shows bytes by caller only.

| Guess | Finding | Why it was wrong |
| --- | --- | --- |
| Rows to tracked objects: 45% | 42% | About right, for the wrong reason: tracking itself is only 7%; reading each column into an object is the rest |
| Reading rows: 25% | 19% | Close. The surprise is what was read: a search vector for every home |
| Writing JSON: 15% | 2% | 30 KB looks like a lot, but the serialiser writes it straight to the response and allocates almost nothing |

**Trace against profile.** In the dashboard's trace, SQL takes about two thirds of the call (Debug build). PostgreSQL runs the main
query in 0.3 ms (`EXPLAIN ANALYZE`). Both are right: the span also holds the transfer and our own reading of the rows. The trace
sees time that passes, with its waiting; the profile sees only what our threads do.

**The Debug build** (Development, 6 pages/s) has the same three costs, but 2 and 3 change places: 41%, then Entity Framework's query
work 21%, then Npgsql 15%. The first cost stays first, because the packages are optimised in both builds.

### Three hypotheses, and what would prove each wrong

1. **Whole tracked entities are the main cost.** Wrong if reading only the needed columns saves less than a fifth of the CPU per page.
2. **The second round trip for statuses costs almost as much as the first.** Wrong if making it narrow changes nothing beyond the noise.
3. **The list's 10 calls to count homes cost more than any line inside a call.** Wrong if one call with the counts leaves the knee where it is.

### Repeat it

```bash
perf/run-process.sh    # in one terminal: Release, relay off, port 5090. Ctrl+C stops it
dotnet run -c Release --project tools/LoadRunner -- --rate 18 --seconds 180    # in another
P=$(lsof -tiTCP:5090 -sTCP:LISTEN)
dotnet dotnet-counters monitor -p $P --counters System.Runtime
dotnet dotnet-trace collect -p $P --duration 00:00:30 --format speedscope -o cpu.nettrace    # open cpu.speedscope.json at speedscope.app
dotnet dotnet-trace collect -p $P --duration 00:00:15 --profile gc-verbose -o gc.nettrace    # open in the .NET Events Viewer: Tree View, GCAllocationTick, Events Count (an event is about 100 KB; "Allocation Size" hides small objects)
```

In `dotnet-tools.json`, keep `aspire.cli` last: SDK 11.0.101 gives every tool listed after it the command `aspire`, and a clean
restore fails.

Shares count only pool threads that are running: most threads in the file are asleep. Delete the files afterwards: they're large
and hold this machine's paths.

### For later: search doesn't use its index

`GET /v1/units/search` has a GIN index on `search_vector`, but as `homebuild_app` PostgreSQL doesn't use it: row-level security must
filter first, and `ts_match_vq` isn't `LEAKPROOF`. It reads all 2,500 of the builder's homes and tests each. That takes 0.6 ms, so it
doesn't matter yet. It grows with the builder's catalogue, not with the number of matches.

## One change at a time

### What we expected, written before each change

Half of the pages are the list, so an average page makes 5.5 units calls and allocates 9.4 MB. The knee is at 20 pages a second.

| Change | Expected |
| --- | --- |
| A. `ListUnits` reads four columns, not whole tracked homes | A call allocates half as much; CPU per page falls by a third; the knee moves from 20 to 28 |
| B. `StatusesAsync` reads two columns, untracked | A quarter less memory again; CPU per page falls by a tenth; the knee moves by 3 |
| C. The list asks once for all the counts, not once for each development | 9 calls fewer on every list page; CPU per page falls by two thirds; the knee doubles |
| D. The cursor without encryption | Nothing a caller would notice |

### What happened

**In a benchmark** (`perf/bench.sh`, 250 homes). Read the bytes, not the times:

| Read | Allocated | Against today's |
| --- | --- | --- |
| Homes: whole and tracked (before) | 1,003 KB | |
| Homes: whole, untracked | 376 KB | −62% |
| **Homes: four columns (A)** | **156 KB** | **−84%** |
| Statuses: whole and tracked (before) | 398 KB | |
| **Statuses: two columns (B)** | **171 KB** | **−57%** |
| Counts for one list page: every development's homes and statuses, with A and B | 3,307 KB | |
| **Counts for one list page: one query (C)** | **65 KB** | **−98%** |

The reads of homes and statuses take 17.5 to 20 ms, and about 14 of those aren't ours: Docker Desktop's port forwarding holds back answers of
16 KB or more. That also flatters C's time (379 ms before, 1 ms after), because its answer is small and the old way makes 20 reads, two for each development.
On PostgreSQL's own Docker network they take 0.2 ms. Every latency here includes that delay, before and after alike.

**Under load**, three 2-minute runs each at 18 pages/s. The noise is 5 ms of p95 and 1 point of CPU:

| | p95 | CPU | Memory | Highest rate that held | Rate that failed |
| --- | --- | --- | --- | --- | --- |
| Before | 68, 67, 72 ms | 43% | 192 MiB | 20 pages/s | 22 |
| A | 36, 40, 40 ms | 22% | 207 MiB | 40 | 44 |
| A and B | 37, 38, 37 ms | 19% | 179 MiB | 48 | 52 |
| A, B and C | 30, 30, 30 ms | 10% | 158 MiB | 220 | not reached |

| Change | Decision |
| --- | --- |
| A | **Kept.** CPU per page halves and one container serves twice the visitors, for one `Select` |
| B | **Kept.** p95 doesn't move beyond the noise, but the knee does: 48 pages/s against 40. It's one `Select` too |
| C | **Kept.** The list makes 2 calls instead of 11, and CPU per page halves again. One endpoint and one query |
| D | **Rejected before writing it.** Writing and reading a cursor takes 5.3 µs of a 17.6 ms request: 0.03% (command below) |
| Whole homes, untracked | **Rejected.** As simple as A, and it allocates 2.4 times as much |

The 17.6 ms is the median of the last 150 of 400 requests, one at a time, to version 2 of the units list with a cursor. `$DEV` is a development's id, and
`$NEXT` the URL-encoded `next` of its first page:

```bash
perf/run-api.sh
for i in {1..400}; do curl -s -o /dev/null -w '%{time_total}\n' -H 'X-Tenant-Id: 0199a4f0-0000-7000-8004-000000000001' \
  "http://localhost:5090/v2/developments/$DEV/units?after=$NEXT"; done | tail -150 | sort -n | sed -n 75p
```

**The guesses were too low for A** (28 expected, 40 measured): fewer rows held in memory also means that connections go back sooner, and
running out of connections is what breaks the API. The knee is still a cliff.

**In visitors:** one container at 0.5 CPU held 220 pages a second for a minute, at 35% CPU, where it used to hold 20. Launch evening needs
50. That's one container instead of three, with four times the room; run two so that losing one doesn't matter. At 220 the runner and
PostgreSQL share this Mac, so treat it as "far more than enough", not as a promise.

**Without Docker Desktop's delay** (the API on PostgreSQL's own network) p95 at 18 pages/s is 14 ms.

## When threads run out

We planted a call that blocks a pool thread for 200 ms in every request, and ran the API with one CPU (`DOTNET_PROCESSOR_COUNT=1`) at
18 pages/s. **The sign is latency that explodes while the CPU does nothing.** This build had changes A and B but not C, so a page still made
6.5 calls: 117 calls/s × 0.2 s means 23 threads held at any moment, and the pool starts with one. With C it's 36 calls/s, so about 7.

| 200 ms spent in | p95 | Errors | Threads | Queue | CPU |
| --- | --- | --- | --- | --- | --- |
| Nothing (before) | 33 ms | 0 | 2 to 5 | 0 | 0.25 |
| Blocking on a task (`GetAwaiter().GetResult()`) | 30 s: every call timed out | 99% | 17 → 507, still rising | 7,200 | 0.02 |
| `Thread.Sleep` | 30 s, then 0.24 s after 80 s | 1.5% | 13 → 50 | 185, then 0 | 0.45 |
| `await` (after) | 247 ms | 0 | 2 to 4 | 0 | 0.3 |

- **Blocking on a task never recovers.** The timer that would end the wait needs a pool thread too, and they're all waiting. The pool adds
  four a second, but each new one takes a queued request and gets stuck. `Thread.Sleep` ends by itself, so the pool catches up.
- **A minimum of 100 threads looks like a fix:** p95 239 ms for both at 18 pages/s. At 90 pages/s it collapses as before: 585 calls/s × 0.2 s
  needs 117 threads. It costs memory for each thread, and only moves the point where it breaks.
- **C14's alarms** would see the errors, and so buyers' trouble, but not the cause: CPU is low and no alarm watches threads.

Two commands find it:

```bash
dotnet dotnet-counters monitor -p $P --counters System.Runtime    # thread_pool.thread.count and queue.length climb, cpu.time doesn't
dotnet dotnet-stack report -p $P                                  # twice, a few seconds apart
```

An idle pool thread waits directly under `WorkerThreadStart`. A stuck one has `ThreadPoolWorkQueue.Dispatch` above that: it's in the middle of
some work. Look for the first frame of ours that most of them share.

CA1849 now fails the build on `.Result`, `.Wait()` and `Thread.Sleep` in an `async` method. It wouldn't have caught this one: it misses
`GetAwaiter().GetResult()`, `Task.WaitAll`, a block inside a synchronous helper, and everything in a `.razor` file's `@code`.

## The runtime in a small container

The API's first log line says what it runs with. .NET rounds the CPU limit up, and with one CPU it uses workstation GC whatever the project
asks for. So staging's 0.5 CPU never ran the server GC that ASP.NET Core sets by default, and there's nothing to compare there.

Each mode ran two minutes at **100 pages/s** (at 18, after the changes above, the API is nearly idle), with 768 MB, on the same image. No errors:

| CPUs | GC | p95 | Memory, most | Gen0, Gen1, Gen2 | Pauses in total |
| --- | --- | --- | --- | --- | --- |
| 0.5 | Workstation | 33 ms | 159 MiB | 1023, 454, 2 | 1.33 s |
| 2 | Workstation | 36 ms | 155 MiB | 1021, 457, 2 | 1.51 s |
| 2 | Server | 35 ms | 185 MiB | 285, 0, 0 | 0.30 s |
| 2 | Server, repeated | 36 ms | 189 MiB | 449, 0, 0 | 0.41 s |
| 2 | Server with DATAS (the default at 2 CPUs) | 36 ms | 200 MiB | 756, 133, 1 | 1.04 s |

Server GC lets Gen0 grow larger before it collects, so it collects less often and pauses less. Nobody notices: even the most pauses are
1.3% of the time, spread over 1,480 collections of about 1 ms. p95 differs by less than the noise (5 ms).

**Too little memory** (0.5 CPU, 40 s at 100 pages/s): at 256, 192 and 160 MB the API runs as before, with p95 at 35 ms. At 128 MB and at 112 MB it's
killed during the warm-up. There's no exception in the log, and no slow decline either: the container isn't there any more (exit code 137, out of memory).
On staging that shows in the stopped ECS task's reason, never in the application's log.

To read the runtime's counters from the deployed image, which has no shell:

```bash
TOOLS=1 perf/run-api.sh
perf/tools.sh dotnet-counters ps    # must say HomeBuild.Api.dll; without the shared process list a tool finds only itself
perf/tools.sh dotnet-counters collect -p 1 --counters System.Runtime --duration 00:02:00 --format csv -o /results/gc.csv
```

To repeat the table: start each mode, check the start-up line, warm up for two minutes while climbing (45 s at 3 pages/s, 25 s at 10, 20 s at 30,
15 s at 60, 15 s at 100), then start the counters and the load together. Every run sent 200.0 calls/s and got 200.0 answered, so all were fair.

```bash
CPUS=2 TOOLS=1 perf/run-api.sh -e DOTNET_gcServer=0                                       # workstation
CPUS=2 TOOLS=1 perf/run-api.sh -e DOTNET_gcServer=1 -e DOTNET_GCDynamicAdaptationMode=0   # server
CPUS=2 TOOLS=1 perf/run-api.sh -e DOTNET_gcServer=1                                       # server with DATAS
docker logs homebuild-perf-api | grep Runtime
dotnet run -c Release --project tools/LoadRunner -- --rate 100 --seconds 120 --warmup 0
```

In the CSV, add up `dotnet.gc.collections` for each generation and `dotnet.gc.pause.time`. The memory is the highest that `docker stats` showed.
**Start-up,** from `docker run` to the first `/alive` answer, asked every 50 ms: 2.4, 2.4 and 2.1 s at 0.5 CPU, then 1.2 to 1.5 s for the first query. At 2 CPUs: 1.0 and 0.6 s.
