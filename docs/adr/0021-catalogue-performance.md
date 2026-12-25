# ADR-0021: Catalogue performance: what we changed, what we didn't, and the garbage collector

Status: accepted (C15 Lab 5, 2026-12-25)

## Context

On launch evening 500 people browse one builder's homes: 50 pages a second. The promise is p95 under 300 ms for each API call, and under 1%
errors. One container (0.5 CPU, 768 MB) held 20 pages a second; at 22 it collapsed. All the numbers are in `docs/performance.md`.

## Decision

**Read less.** One container now holds at least 220 pages a second in our test. At 18 pages a second, p95 went from 68 to 30 ms and CPU from 43% to 10%.

| Change | Decision | Why |
| --- | --- | --- |
| The units list reads four columns, not whole homes | Kept | CPU halves, and the most a container holds goes from 20 to 40 pages/s |
| The statuses query reads two columns | Kept | p95 doesn't move, but 40 becomes 48. It's one line |
| One call counts the available homes of every development | Kept | The list page makes 2 calls, not 11; CPU halves again |
| A cursor without encryption | Rejected | It's 5 µs of an 18 ms request: 0.03% |
| Whole homes, but untracked | Rejected | As simple as reading four columns, and it allocates 2.4 times as much |
| Server GC | Rejected | See below |

**Workstation GC, set in the project file.** With one CPU .NET uses it anyway. With two, server GC paused 0.3 to 0.4 s in two minutes against 1.5 s,
but p95 was the same and it took 30 MiB more. DATAS, which .NET would choose at two CPUs, paused 1.0 s and took 45 MiB more. Setting it means that a bigger container doesn't change the collector without anyone deciding to.

**No Native AOT for the API.** From `docker run` to the first health answer takes 2.1 to 2.4 s at 0.5 CPU, and the first query 1.2 to 1.5 s more. Only a
deployment or a new container waits for that, a few times a day, while the old containers still answer. It pays in a Lambda function, where a
person can wait for a cold start. The API would also have to give up what relies on reflection, and we haven't tested what that is.

## Consequences

- Launch evening needs one container for the load. Run two, so that losing one doesn't matter.
- **A cold container is still the weak point.** Its first minute costs about eight times as much CPU for each call, so new containers must start before
  the visitors arrive. Scaling out during a peak may come too late.
- **The knee is a cliff.** Past it, the API uses up PostgreSQL's connections and then its memory. C17 (resilience) should limit the pool and shed load.
- **Don't add a cache for this page yet:** at 100 pages a second, twice launch evening, the container used 19% of a CPU, out of the 50% it has. C16 should cache only what a new
  measurement points at.
- Measure again if a builder has many more than 2,500 homes, if a page makes new calls, or if the container gets more than one CPU.
