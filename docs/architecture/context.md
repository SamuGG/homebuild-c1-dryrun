# HomeBuild: system context and containers (C4 levels 1 and 2)

## System context

```mermaid
flowchart TB
    buyer(["Buyer<br/>reserves a home, follows its build"])
    staff(["Staff<br/>admins, sales agents, site managers"])
    homebuild["HomeBuild<br/>new-build homes: catalogue, reservations, build progress, stage payments"]
    cognito["Amazon Cognito<br/>sign-in, groups as roles"]
    stripe["Stripe<br/>deposits and stage payments (from C8)"]
    aws["AWS<br/>S3 for floor plans and diary photos, SSM for secrets"]

    buyer -- "browses, reserves, reads progress (HTTPS)" --> homebuild
    staff -- "manages catalogue, board, milestones, diary (HTTPS)" --> homebuild
    homebuild -- "OIDC sign-in, JWT validation" --> cognito
    homebuild -- "charges (C8)" --> stripe
    homebuild -- "pre-signed uploads, parameters" --> aws
```

## Containers

```mermaid
flowchart TB
    buyer(["Buyer"])
    staff(["Staff"])

    subgraph homebuild [HomeBuild]
        web["HomeBuild.Web<br/>Blazor static SSR + one interactive island; backend-for-frontend, auth cookie"]
        api["HomeBuild.Api<br/>ASP.NET Core minimal APIs, modules (see components.md)"]
        db[("PostgreSQL<br/>schemas catalogue, sales, tenancy, construction, payments; RLS per tenant")]
    end

    s3[("Amazon S3<br/>floor-plans/, incoming/, diary/")]
    cognito["Amazon Cognito"]
    stripe["Stripe (C8)"]

    buyer -- "HTTPS" --> web
    staff -- "HTTPS" --> web
    web -- "HTTPS + bearer token (/v1, /v2)" --> api
    web -- "OIDC code flow" --> cognito
    api -- "EF Core / Npgsql as homebuild_app" --> db
    api -- "assume upload role, sign POSTs" --> s3
    buyer -. "upload straight to S3 (pre-signed POST)" .-> s3
    staff -. "upload straight to S3 (pre-signed POST)" .-> s3
    api -- "JWKS" --> cognito
    api -. "charges (C8)" .-> stripe
```
