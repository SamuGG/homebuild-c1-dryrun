# HomeBuild

## Conventions
- Commits follow Conventional Commits (`feat:`, `fix:`, `chore:`, `test:`, `docs:`).
- Warnings are errors (`Directory.Build.props`). Don't suppress a rule without a scoped, commented reason.
- Package versions live only in `Directory.Packages.props`; never put `Version` on a `PackageReference`.
- Never paste secrets or tokens into code, config, commits, logs or prompts.

## Build and test
- `dotnet build`
- `dotnet test`
