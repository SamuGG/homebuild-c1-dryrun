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


## Secret scanning

Install betterleaks 2.0.3, then turn the pre-commit hook on, once per clone:

```bash
git config core.hooksPath .githooks
```

Every commit is then scanned for secrets, AWS account IDs and passwords (`.betterleaks.toml`), together with the history
behind it, and for this machine's own AWS account IDs and profile names (`scripts/scan-staged.sh`). The `secrets` job
runs the first scan on every pull request. Use `111122223333` where code needs an account ID and `<account>` in prose.

If a commit is blocked, take the value out of the code, unstage the file and run `git prune --expire=now`, which removes
the copy `git add` left in `.git`. Never add a real value to `.betterleaksignore`: revoke it and replace it.