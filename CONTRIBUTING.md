# Contributing

Every change reaches `main` through a branch, a pull request and a green `build` check.

## Dependabot NuGet PRs failing with NU1004

Dependabot updates `Directory.Packages.props` but not the lock files, so `dotnet restore --locked-mode` fails with `NU1004`. Fix the PR:

```bash
gh pr checkout <n>
dotnet restore --force-evaluate
git commit -am "chore: update lock files"
git push
```
