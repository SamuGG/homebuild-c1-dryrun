# HomeBuild

## Conventions
- Commits follow Conventional Commits (`feat:`, `fix:`, `chore:`, `test:`, `docs:`).
- Warnings are errors (`Directory.Build.props`). Don't suppress a rule without a scoped, commented reason.
- Package versions live only in `Directory.Packages.props`; never put `Version` on a `PackageReference`.
- Never paste secrets or tokens into code, config, commits, logs or prompts.
- In prompts, use placeholders (`<api-key>`, `<access-token>`, `<connection-string>`) instead of real values; for a token's claims, decode an expired one.
- Secrets live in user-secrets locally and in SSM Parameter Store (`/homebuild/{env}/`, `SecureString`) in AWS; `No_secrets_in_appsettings` guards the `appsettings*.json` files.

## Build and test
- `dotnet build`
- `dotnet test`

## Architecture
The API is a modular monolith: each module is `HomeBuild.Api.Modules.{Name}` with a `{Name}Module` class and a `public const string Name`, and has a box with that ID in `docs/architecture/components.md` (`ModuleDiagramTests` fails otherwise, both ways). Catalogue, Sales and Construction are vertical slices on their own `DbContext` and schema; Payments is ports and adapters: `HomeBuild.Payments.Core` references only `HomeBuild.Domain` (no EF Core, no ASP.NET), adapters live in `HomeBuild.Payments.Infrastructure`, and the API is the composition root (`ReferenceTests` pins every project reference). A module reaches another only through its public interfaces (`ICatalogueQueries`, `IUnitAvailability`, `IBuildProgressQueries`) or by handling its domain events after commit (`IDomainEventHandler<T>`, idempotent, see `docs/architecture/events.md`); never use another module's internal types or tables. Every tenant table gets `tenant_id`, `homebuild_app` grants and the `tenant_isolation` RLS policy in its migration; take a resource's tenant, development or owner from the stored row, never from the request. Record significant decisions as ADRs in `docs/adr/` and index them in its README.

## Transactions and external calls

Every context has `EnableRetryOnFailure`, so a user transaction must run inside `db.Database.CreateExecutionStrategy().ExecuteAsync(...)`: a retry replays the whole unit of work, so each attempt starts with `ChangeTracker.Clear()` (on every context it touches). Outside the strategy, `BeginTransaction` succeeds but the first query throws "does not support user-initiated transactions". No external call (Stripe, S3, email) happens inside a database transaction: write the intent, commit, call out, then record the result in a second step. The Stripe adapter enforces this (`OpenTransactions`). Transactions stay short, at Read Committed unless an ADR says otherwise.
