# Test strategy (C6)

Each layer exists for a class of bug it catches cheaply. Times are from `scripts/test-times.sh` (Debug, this Mac, 1 Dec 2026); CI prints the same table in its job summary on every run.

| Layer | Where | Catches | Costs | Runs | Time now | Budget |
| --- | --- | --- | --- | --- | --- | --- |
| Unit (domain rules) | `tests/HomeBuild.Domain.Tests` | wrong rules: boundaries, currency, state transitions | nothing external; ~1 s | every PR | 26 tests, 1.0 s | < 10 s |
| Component | `tests/HomeBuild.Web.Components.Tests` (bUnit) | UI components: rendering, parameters, events, one accessibility rule each | in-process; ~1.5 s | every PR | 10 tests, 1.4 s | < 10 s |
| Web integration | `tests/HomeBuild.Web.Tests` | page wiring: SSR, streaming, forms, antiforgery, BFF token handling (fake API) | in-process host; ~2 s | every PR | 11 tests, 1.6 s | < 15 s |
| API integration | `tests/HomeBuild.Api.Tests` | endpoint wiring against real PostgreSQL: mapping, migrations, auth policies, RLS, concurrency | Docker (Testcontainers); ~30 s | every PR | 107 tests, 31.6 s | < 90 s |
| Contract | OpenAPI files compared in CI (Lab 2: `contracts/`) | unreviewed API shape changes | one build | every PR | in the build | — |
| Boundary | the compiler (separate Payments projects, `internal`), `tests/HomeBuild.Architecture.Tests` (allowed references per project, from assemblies and project files) and `ModuleTests` (C2, namespaces inside the API) | dependencies between projects and modules | reflection; ~1 s | every PR | 11 tests | < 5 s |
| Module rules | `tests/HomeBuild.Payments.Tests` | the Payments core's rules (a deposit is paid once) | in-process | every PR | 2 tests | < 5 s |
| Load runner | `tests/HomeBuild.LoadRunner.Tests` | a load test that lies: waiting for answers, counting from the wrong time, passing on empty answers | in-process server; ~1 s | every PR | 12 tests | < 5 s |
| API journeys | Bruno collection and red team in CI | the deployed API's behaviour over HTTP, attacks | API + Postgres in CI; ~10 s | every PR | — | < 60 s |
| End-to-end | Playwright journeys (Lab 5) | a user can actually do the thing in a browser | real Cognito sign-in, browsers | local, opt-in | — | < 3 min |

**PR pipeline budget: under 8 minutes** end to end (C5's last runs: 3 m 14 s to 3 m 43 s).

## Conventions

- Names say the behaviour in the C1 style: `Thing_does_X_when_Y` (an underscore-separated sentence).
- One assertion style: TUnit's awaited `await Assert.That(actual).…`, most specific first (`IsTypeOf<T>()` returns the typed value, so read its members from that). Related checks go in one `using (Assert.Multiple())` block, so a failure reports all of them.
- Test data comes from builders (`tests/HomeBuild.Testing`, `using static HomeBuild.Testing.TestData`): `AUnit().Reserved().InDevelopment(dev).Build()`, `AReservation().Expired().Build()`, and `ADevelopment()` in the API tests. Builders are valid by default and change one thing per call; a test sets only what its name is about.

## Rules: boundaries and the tests that bite (C6 Lab 2)

Boundaries are written first, then as named rows: a `[MethodDataSource]` yielding `TestDataRow<…>(…, DisplayName: "minimum")`. Each rule was then broken on purpose; the table records which named test failed. A break no test notices gets a new row.

### Deposit (`Unit.Reserve`): minimum ≤ deposit ≤ price, in the price's currency
Rows in `DepositRuleTests`: zero; minimum minus one penny; minimum; minimum plus one penny; price minus one penny; the price; price plus one penny; and a deposit in another currency.

### Money: amount ≥ 0, ISO 4217 currency, no mixed-currency arithmetic
Rows in `MoneyRuleTests`: minus one penny; zero; one penny; lower-case, two-letter, four-letter and digit currencies; same-currency sum; mixed-currency sum.

### Reservation state
`ReservationStateTableTests`: every (state, action) pair, 4 states × 4 actions (expire early, expire due, confirm, cancel) = 16 rows. `Table_covers_every_state_and_action` fails if a state or a transition method has no rows (checked: deleting the `Cancelled → confirm` row fails it with `Not found: Tuple ("Cancelled", "confirm")`).

### Breaks and the tests that caught them

| Rule | Break | Caught by |
| --- | --- | --- |
| Deposit minimum | `deposit < minimum` → `<=` | `minimum` |
| Deposit maximum | `deposit > price` → `>=` | `the price` |
| Deposit minimum | minimum check removed | `zero`, `minimum minus one penny`, `Deposit_below_minimum_or_above_price_is_rejected(499)`, `Deposit_below_minimum_returns_DepositRejected` |
| Deposit currency | currency check removed | `Deposit_in_another_currency_than_the_price_throws`, `Deposit_in_other_currency_is_rejected` |
| Money amount | negative check removed | `minus one penny`, `Money_rejects_negative_amount` |
| Money currency | upper-case check loosened to any letter | `lower-case currency` |
| Money addition | mixed-currency check removed | `Adding_mixed_currencies_throws` and two older tests |
| Cancel | `Confirmed → Cancelled` removed | `Confirmed → cancel → Cancelled`, `Confirmed_reservation_can_be_cancelled` |
| Expire | `now >= expiresAt` → `>` | `Held → expire due → Expired` (and, through the builder's `Expired()`, every `Expired → …` row) |

## API contract (C6 Lab 2)
The build writes the OpenAPI documents to `contracts/` (`openapi.json`, `openapi_v2.json`), which are committed. CI builds, then runs `git diff --exit-code contracts/`: any change to the API's shape has to arrive as a reviewed diff in the PR.

## Integration tests (C6 Lab 3)

- **One PostgreSQL container per test session:** `[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]` on every class; the fixture is an `IAsyncInitializer` (`max_connections=500`). Migrations run once, into `homebuild_template` (unpooled, or the copy fails with `55006`).
- **A database per test:** `NewDatabaseAsync()`/`NewApiAsync()` copy the template (`CREATE DATABASE … TEMPLATE`, about 13 ms), so no test shares data and TUnit runs them all in parallel. The API suite went from 22.7–24.1 s (xUnit, shared database, one at a time) to 10.8–12.0 s.
- **Users in one attribute:** `[AsBuyer(Tenant = "A")]`, `[AsStaff("sales-agent")]`. `TestAuthHandler` builds the same claims as C4's access token plus the tenant claim. Tests without an attribute go through real JWT validation (`TokenValidationTests`).
- **No fixed order:** TUnit runs tests in parallel in no fixed order, so a test that depends on another fails at once. Nothing uses `[NotInParallel]`; add one only with a comment saying why.
- **Never fake the database:** with EF Core's in-memory provider the race test fails before it starts. It can't map `Money` (`KeyNotFoundException: The given key 'Property: Unit.Price#Money.Amount (decimal) Required' was not present in the dictionary`), and it has no `xmin` row version, no partial unique index, no transactions and no row-level security, which the race and tenancy tests depend on.

## Boundaries (C6 Lab 4)

- Payments is its own projects: `HomeBuild.Payments.Core` (commands, events, ports, rules; references only `HomeBuild.Domain`) and `HomeBuild.Payments.Infrastructure` (adapters; references the core). The core referencing the infrastructure is a build error (`MSB4006: There is a circular dependency`). Types are `internal` unless they are the module's contracts; only `HomeBuild.Payments.Tests` sees internals. The API using an internal type: `CS0122: 'PaymentReferences' is inaccessible due to its protection level`.
- `ReferenceTests` checks each project's allowed HomeBuild references in both the compiled assembly and the project file (an unused `ProjectReference` never reaches the assembly).
- Gap (for ADR-0005): inside `HomeBuild.Api`, a Sales slice that uses a Catalogue type only inside a method body passes C2's `ModuleTests`, which see types through reflection, not method bodies.

## End-to-end and flakiness (C6 Lab 5)

- `tests/HomeBuild.E2E.Tests` (Playwright, Chromium): the anonymous catalogue journey, the buyer's reservation into My Home, and staff filtering the milestone board; each checks its main pages with the keyboard (every link, button and field reachable by Tab, each with a visible focus outline). Escape closing a dialog is checked on the Development-only `/dev/components` gallery.
- Opt-in and local: `HOMEBUILD_E2E=1`, the API and web app running, `HOMEBUILD_E2E_OWNER_CONNECTION` (the journeys reset their unit as the database owner; under `aspire run` it is `Host=localhost;Port=5432;Database=homebuild;Username=postgres;Password=<postgres-password>`, from `dotnet aspire secret get Parameters:postgres-password`). CI has no Cognito sign-in and installs no browser.
- Sign-in once with `scripts/e2e-users.sh` (it reuses C4's user script and saves Playwright storage state in `tests/HomeBuild.E2E.Tests/.auth/`, git-ignored). The tokens live in the encrypted session cookie, so a web app restart keeps the session; sign in again when the cookie (8 h) or the refresh token (1 day) expires.
- The buyer journey reserves once per run as the same buyer: keep repeated runs under the API's limit of 10 reservations a minute per buyer (start runs at least 7 s apart; a passing run takes about 5.5 s, so a 4 s pause is not enough).
- Keyboard walk: `<FocusOnNavigate>` moves focus to the `h1` when blazor.web.js starts, which can land mid-walk, so the walk goes round the page twice (Tab wraps).
- Islands: the board sets `data-interactive` from `RendererInfo.IsInteractive`; tests wait for `true` before changing anything. Selecting a stage before that (50× CPU throttling, no wait) loses the change.
- **Flaky tests:** `ExpiryCheckTests` once read `DateTimeOffset.UtcNow` and shared a static list. Under xUnit, 23 of 50 seeded orders failed. Under TUnit, run in parallel with no order, it failed 0 of 50; ordering it after the test that leaves the state (`[DependsOn]`) failed it 20 of 20, as did a 5 µs clock margin. Now each test has its own `FakeTimeProvider` and data: 100 of 100 runs pass. No retries anywhere.
