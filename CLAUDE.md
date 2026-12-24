# HomeBuild

## Working here
- One test project: `dotnet test --project tests/HomeBuild.<Name>.Tests`. The Api and Workers tests start PostgreSQL in Docker, `Infra` needs Node, and `E2E` needs the whole system running; the others need nothing. Test conventions are in `docs/testing.md`.
- Commits follow Conventional Commits.
- Don't suppress an analyser rule without a scoped, commented reason: warnings are errors here, so a silent suppression hides the only signal.
- Comments say why, never what was removed. Delete dead code; git keeps it.

## Secrets
The repository and its CI logs are public.
- Never put a secret, token or password in code, config, commits, logs or prompts, not even a test password: tests generate theirs. An account ID is `111122223333` in code and `<account>` in prose.
- Secrets live in user-secrets locally and in SSM Parameter Store (`/homebuild/{env}/`) in AWS.
- Never skip the hooks with `--no-verify`: CI finds the leak only after it's pushed, when the value has to be revoked.

## Architecture
A modular monolith: one folder per module in `src/HomeBuild.Api/Modules`, each keeping its data in its own schema, so that a module can become a service later.
- Reach another module only through its public interfaces or its messages, never its internal types or tables. Anything else ties the two together for good.
- Something another module must react to goes through the outbox and SQS (`docs/messaging.md`), so it survives a crash. Consumers are idempotent, because messages arrive more than once.
- Payments is ports and adapters: money rules must be testable without Stripe or a database. `HomeBuild.Payments.Core` references only `HomeBuild.Domain`. The other modules are plain vertical slices; don't add layers to them.
- Take a resource's tenant, development or owner from the stored row, never from the request: a caller can change the request.
- A new tenant table needs `tenant_id`, `homebuild_app` grants and the `tenant_isolation` row-level security policy in its migration. Without the policy, one forgotten filter shows another company's data.
- A new module needs a box in `docs/architecture/components.md`; a significant decision needs an ADR in `docs/adr/`.

## Transactions and external calls
- Every context retries on failure, so run a transaction inside `db.Database.CreateExecutionStrategy().ExecuteAsync(...)`. A retry replays the whole unit of work: start each attempt with `ChangeTracker.Clear()` on every context it touches, or the retry skips work silently.
- Never call Stripe, S3 or email inside a transaction: a rollback can't undo the call. Write the intent, commit, call out, then record the result.
- Keep transactions short and at Read Committed, unless an ADR says otherwise.
