# Test strategy (C6)

Each layer exists for a class of bug it catches cheaply. Times are from `scripts/test-times.sh` (Debug, this Mac, 1 Dec 2026); CI prints the same table in its job summary on every run.

| Layer | Where | Catches | Costs | Runs | Time now | Budget |
| --- | --- | --- | --- | --- | --- | --- |
| Unit (domain rules) | `tests/HomeBuild.Domain.Tests` | wrong rules: boundaries, currency, state transitions | nothing external; ~1 s | every PR | 26 tests, 1.0 s | < 10 s |
| Component | `tests/HomeBuild.Web.Components.Tests` (bUnit) | UI components: rendering, parameters, events, one accessibility rule each | in-process; ~1.5 s | every PR | 10 tests, 1.4 s | < 10 s |
| Web integration | `tests/HomeBuild.Web.Tests` | page wiring: SSR, streaming, forms, antiforgery, BFF token handling (fake API) | in-process host; ~2 s | every PR | 11 tests, 1.6 s | < 15 s |
| API integration | `tests/HomeBuild.Api.Tests` | endpoint wiring against real PostgreSQL: mapping, migrations, auth policies, RLS, concurrency | Docker (Testcontainers); ~30 s | every PR | 107 tests, 31.6 s | < 90 s |
| Contract | OpenAPI files compared in CI (Lab 2: `contracts/`) | unreviewed API shape changes | one build | every PR | in the build | — |
| Boundary | `ModuleTests` (C2) and the reference test (Lab 4) | dependencies between modules and projects | reflection; < 1 s | every PR | in API tests | < 5 s |
| API journeys | Bruno collection and red team in CI | the deployed API's behaviour over HTTP, attacks | API + Postgres in CI; ~10 s | every PR | — | < 60 s |
| End-to-end | Playwright journeys (Lab 5) | a user can actually do the thing in a browser | real Cognito sign-in, browsers | local, opt-in | — | < 3 min |

**PR pipeline budget: under 8 minutes** end to end (C5's last runs: 3 m 14 s to 3 m 43 s).

## Conventions

- Names say the behaviour in the C1 style: `Thing_does_X_when_Y` (an underscore-separated sentence).
- One assertion style: xUnit's `Assert.*`, most specific first (`Assert.IsType<T>` before reading its members).
- Test data comes from builders (`tests/HomeBuild.Testing`, `using static HomeBuild.Testing.TestData`): `AUnit().Reserved().InDevelopment(dev).Build()`, `AReservation().Expired().Build()`, and `ADevelopment()` in the API tests. Builders are valid by default and change one thing per call; a test sets only what its name is about.
