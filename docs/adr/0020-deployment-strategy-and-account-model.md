# ADR-0020: Deployment strategy per service, and the production account model

Status: accepted (C13 Lab 5, 2026-12-22)

## Context

Staging and production deploy from one pipeline (C13 Labs 1–3), and a schema change is safe for a rolling deployment only
when both versions work with it (Lab 4). Lab 5 needs a fast, tested way back for a bad release, and a decision on where
production lives. Constraints: no domain of our own, no NAT gateway, environments that are destroyed between sessions,
and a budget measured in cents per hour.

## Decision

| Service | Strategy | Why |
| --- | --- | --- |
| API | ECS blue/green on a Fargate service behind its own internal Application Load Balancer; a release check (Lambda) on the test listener before production traffic moves; 3-minute bake; rollback on 5xx rate (> 5%) and p99 latency (> 1.5 s for 2 minutes) | The API is what the web app, Bruno and integrations call: it gets the strongest gate and an instant switch back (the old tasks keep running through the bake) |
| Web app | ECS Express Mode (its canary deployment with built-in alarm rollback) | Server-rendered pages over the API: a bad release shows quickly, and Express Mode's managed load balancer and certificate save a second load balancer and a domain |
| Workers | Rolling, with the deployment circuit breaker and rollback | No traffic to switch; idempotent handlers (C9) make a brief overlap safe |
| Migrations | Before Compute, expand and contract only (Lab 4) | Every release, and every rollback, must run on the schema that exists |

**HTTPS without a domain.** The API's load balancer is internal; CloudFront reaches it through a VPC origin and serves
it on `*.cloudfront.net`. The default certificate can't set a minimum TLS version (cdk-nag CFR4, acknowledged); a domain
and an ACM certificate would remove that exception and give stable URLs across re-creations.

**Production account model.** Production stays in the same AWS account as staging for this course, separated by
environment-scoped names, tags (`env`), IAM roles (one OIDC deploy role per GitHub environment, Lab 2) and the required
reviewer on the `production` environment. A real deployment would put production in its own account in an AWS
Organization: the account is the strongest boundary AWS has (Lab 3 issue 8: both deploy roles can assume the same CDK
bootstrap roles in a shared account), and service quotas, costs and blast radius split cleanly.

## Consequences

- The API's load balancer adds about $0.03/h to staging; CloudFront and the release check cost cents.
- A manual rollback is `aws ecs update-service` to the previous task definition (`docs/runbooks/rollback.md`); afterwards
  CloudFormation differs from what runs until the next deploy, so the bad change must be reverted on `main`.
- Blue/green deploys take the bake time longer than rolling ones.
- The web app has no command to roll back: a bad web release is reverted through the pipeline.
- Moving production to its own account later means a second CDK bootstrap, the OIDC provider and deploy role there, and
  cross-account ECR pulls for promotion.
