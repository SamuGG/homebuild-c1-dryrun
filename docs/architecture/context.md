# HomeBuild: system context and containers (C4 levels 1 and 2)

Updated in C10 Lab 6: Extras and Aftercare (C10), messaging, schedules and the notifications function (C9), Stripe (C8).

## System context

```mermaid
flowchart TB
    buyer(["Buyer<br/>reserves a home, follows its build, buys extras, reports snags"])
    staff(["Staff<br/>admins, sales agents, site managers"])
    homebuild["HomeBuild<br/>new-build homes: catalogue, reservations, build progress, payments, extras, aftercare"]
    cognito["Amazon Cognito<br/>sign-in, groups as roles"]
    stripe["Stripe<br/>Checkout for deposits and extras; signed webhooks"]
    aws["AWS<br/>S3, SNS, SQS, EventBridge Scheduler, Lambda, SSM"]

    buyer -- "browses, reserves, pays, reads progress, reports snags (HTTPS)" --> homebuild
    staff -- "manages catalogue, board, milestones, diary, handover, snags (HTTPS)" --> homebuild
    homebuild -- "OIDC sign-in, JWT validation" --> cognito
    homebuild -- "Checkout Sessions, refunds" --> stripe
    stripe -- "webhooks (signed)" --> homebuild
    homebuild -- "files, events, queues, schedules, notifications, parameters" --> aws
    buyer -. "pays on Stripe's hosted page" .-> stripe
```

## Containers

```mermaid
flowchart TB
    buyer(["Buyer"])
    staff(["Staff"])

    subgraph homebuild [HomeBuild]
        web["HomeBuild.Web<br/>Blazor static SSR + one interactive island; backend-for-frontend, auth cookie"]
        api["HomeBuild.Api<br/>ASP.NET Core minimal APIs; modules Catalogue, Sales, Tenancy, Construction, Payments,<br/>Extras, Aftercare, Notifications (see components.md); outbox relays; queue consumers"]
        workers["HomeBuild.Workers<br/>worker host: contracts consumer, DLQ depth check"]
        db[("PostgreSQL<br/>schemas catalogue, sales, tenancy, construction, payments, idempotency,<br/>extras, aftercare, contracts; RLS per tenant; outbox and inbox tables")]
    end

    subgraph aws [AWS]
        sns["Amazon SNS<br/>homebuild-events (filter by type)"]
        sqs[("Amazon SQS<br/>payments, notifications, extras, contracts, scheduled; DLQs")]
        scheduler["EventBridge Scheduler<br/>group homebuild: one-time (reservation expiry, snag reminders)<br/>and recurring (reconcile, cleanup)"]
        lambda["Lambda homebuild-notifications<br/>Native AOT; writes notifications/"]
        s3[("Amazon S3<br/>floor-plans/, incoming/, diary/, snags/, notifications/")]
    end

    cognito["Amazon Cognito"]
    stripe["Stripe"]

    buyer -- "HTTPS" --> web
    staff -- "HTTPS" --> web
    web -- "HTTPS + bearer token (/v1, /v2)" --> api
    web -- "OIDC code flow" --> cognito
    api -- "JWKS" --> cognito
    api -- "EF Core / Npgsql as homebuild_app" --> db
    workers -- "EF Core / Npgsql" --> db
    api -- "outbox relay publishes" --> sns
    workers -- "outbox relay publishes" --> sns
    sns -- "subscriptions" --> sqs
    sqs -- "consumes payments, extras, scheduled" --> api
    sqs -- "consumes contracts" --> workers
    sqs -- "event source: notifications" --> lambda
    api -- "creates and deletes one-time schedules" --> scheduler
    scheduler -- "sends due work" --> sqs
    lambda -- "PutObject notifications/" --> s3
    api -- "reads notifications/ for My Home" --> s3
    api -- "assume upload role: sign POSTs and short-lived GETs" --> s3
    buyer -. "uploads and views photos (pre-signed)" .-> s3
    staff -. "uploads and views photos (pre-signed)" .-> s3
    api -- "Checkout Sessions, refunds" --> stripe
    stripe -- "webhooks: deposits, extras (signed)" --> api
```
