# HomeBuild

A new-build homes platform: a catalogue of developments and units, reservations and sales, construction milestones, payments and aftercare. .NET 11 on ECS Fargate, PostgreSQL on RDS, and AWS CDK in C#.

- Run it locally: `dotnet run --project src/HomeBuild.AppHost` (Docker must be running)
- [Contributing](CONTRIBUTING.md) · [Deploying](docs/deploy.md) · [Rolling back](docs/runbooks/rollback.md) · [Decisions](docs/adr/README.md)

## Verify an image

`main.yml` builds every image and signs a [provenance attestation](https://docs.github.com/en/actions/concepts/security/artifact-attestations) for it: which repository, workflow, commit and runner produced that exact digest. It proves where an image was built, not that it has no flaws. Deployments refuse an image without one (`scripts/verify-images.sh`).

The images are in a private registry, but an image's digest is the SHA-256 of its manifest, and each `main` run publishes the manifests. So anyone with a GitHub account and the [GitHub CLI](https://cli.github.com) can check them:

```bash
gh run download <run-id> -R SamuGG/homebuild-c1-dryrun -n image-manifests -D manifests
gh attestation verify manifests/homebuild-api.json -R SamuGG/homebuild-c1-dryrun \
  --signer-workflow SamuGG/homebuild-c1-dryrun/.github/workflows/main.yml --source-ref refs/heads/main
```

`<run-id>` is a run of `main` from `gh run list -R SamuGG/homebuild-c1-dryrun --workflow main.yml`. The digest printed is the one ECS reports for the running tasks.

With read access to the registry, after `docker login`, verify the image itself:

```bash
gh attestation verify oci://<registry>/homebuild-production-api@sha256:<digest> -R SamuGG/homebuild-c1-dryrun \
  --signer-workflow SamuGG/homebuild-c1-dryrun/.github/workflows/main.yml --source-ref refs/heads/main
```