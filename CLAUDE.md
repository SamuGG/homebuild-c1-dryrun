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
