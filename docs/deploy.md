# Deploying

`scripts/deploy.sh <environment> <cognito-domain-prefix>` deploys one commit, in this order:

1. **Build and push** the API, web, workers and migrations images for `linux-arm64`, tagged with the commit's short SHA. The migrations image carries C3's bundles, also built for `linux-arm64`.
2. **Point the migration task at the new image** (`HomeBuild-<env>-Migrations`, which has its own cluster).
3. **Run the migrations** as a one-off Fargate task in the migration security group, and wait for it to stop. The task applies the bundles as the RDS master user, in C3's order (catalogue, sales, tenancy, construction, payments, idempotency, extras, aftercare, contracts). Then it gives `homebuild_app` its login, with the password from Secrets Manager. The grants and row-level security policies come from the migrations themselves. The script reads the container's **exit code**, not just whether the task started. Anything but 0 stops the deployment.
4. **Deploy Compute**: the API, web app and workers move to the new image.

A failed migration therefore leaves the services on the old image, and the old code against the old schema.

## The rule: migrations work with the code that's running now

Between steps 3 and 4, and during the rolling update in step 4, the **old** code runs against the **new** schema. So every migration must be safe for the code that is deployed before it:

- **Add, don't change.** New tables, new nullable columns, or columns with defaults, and new indexes are fine.
- **Never rename or drop in the same deployment** as the code that stops using the thing. First deploy code that no longer reads it; drop it in a later deployment.
- **No new `NOT NULL` without a default** on a table the old code inserts into.
- **Back-fill data in the migration or in a later step**, never by requiring the new code to have run first.

C13 formalises this as *expand and contract*.

## When a migration fails

Each bundle applies its migrations one at a time, each in its own transaction. PostgreSQL's DDL is transactional, so a failed migration rolls back completely: earlier statements in the same migration are undone and `__EFMigrationsHistory` doesn't record it. Migrations that succeeded before it, in that bundle or in earlier bundles, stay applied. Because of the rule above, they're safe for the running code. Fix the migration and deploy again; nothing needs cleaning up by hand.


## What the pipeline refuses to deploy

Before `deploy.sh`, both deploy jobs run `scripts/verify-images.sh`, which stops the deployment before anything changes if:

- an image, or a migration bundle inside the migrations image, has no provenance attestation from this repository's `main.yml`, run on `main` for this commit;
- an image has a critical finding in its ECR scan that isn't in `security/accepted-findings.txt`. The basic scan doesn't say whether a fix exists, so look it up: if there is one, update the package or base image; if not, list the finding with an owner and a date to look again.

Production copies the digests that were verified, so moving a tag after the check changes nothing. `deploy.sh` run by hand skips the check: use it only for staging.

## Creating an environment

`deploy.sh` and the pipeline deploy only Migrations and Compute. The other stacks are created by hand first, and must be
finished before the pipeline runs: Compute reads their outputs. While staging is destroyed, the repository variable
`STAGING_DOWN` is `true` and a merge to `main` deploys nothing, though its run is green. Before you merge something that must
deploy, run `gh variable delete STAGING_DOWN`.

The logs are public, and AWS's sign-in action writes the role's ID to them, which encodes the account ID. So each role's ID is a secret too:
`AWS_DEPLOY_ROLE_ID` in the `staging` and `production` environments, `AWS_POLICY_VALIDATION_ROLE_ID` for the repository. A role that's created again
gets a new ID. Set the secret again, or the ID shows:

```bash
aws iam get-role --role-name homebuild-deploy-staging --query Role.RoleId --output text | gh secret set AWS_DEPLOY_ROLE_ID --env staging
```

```bash
C=(-c env=staging -c domainPrefix=<cognito-domain-prefix>)
npx cdk deploy "${C[@]}" HomeBuild-staging-{Identity,Storage,Messaging,Scheduling,Notifications,Network,Data,Registry} --exclusively
npx cdk deploy "${C[@]}" HomeBuild-staging-Operations --exclusively \
  --parameters "HomeBuild-staging-Operations:AlertEmail=$HOMEBUILD_ALERT_EMAIL"
```

`C` is an array because zsh passes a string as one argument. Production needs its own `Operations` stack too, before its
first Compute.

`HOMEBUILD_ALERT_EMAIL` is set in your shell or a `*.local` file. It's a `NoEcho` parameter, so the address is in no template,
diff or job log; later deployments keep the value. Then confirm the subscription from the inbox: until you do, the alarms
fire and nobody hears them.

A new environment has new addresses, so after its first `deploy.sh`, by hand:

1. Put the new web address (`scripts/stack-urls.sh staging`) in `infra/cdk.json` (`homebuild:webUrl:staging`) and
   `api-tests/environments/staging.yml`, and deploy Identity again: sign-in returns only to that address.
2. Create the test users with `scripts/cognito-users.sh staging`, and replace the `CI_USERS` secret with the users file
   **without its admin lines**: CI needs no admin.
3. Point the Stripe sandbox's webhook at `<api>/webhooks/stripe`. The signing secret stays the same.
