# HomeBuild API: components (C4 level 3)

The API's modules and the events between them. Each box inside **Modules** has the ID of a module's `Name` constant
(`HomeBuild.Api.Modules.{Name}.{Name}Module`); `ModuleDiagramTests` fails if a module and a box don't match, either way.

```mermaid
flowchart LR
    subgraph modules [Modules in HomeBuild.Api]
        Catalogue["Catalogue<br/>developments, units, prices, floor plans"]
        Sales["Sales<br/>reservations, deposits, buyer progress"]
        Construction["Construction<br/>BuildProgress, site assignments, diary, board"]
        Payments["Payments<br/>host for Payments.Core: stage payments"]
        Extras["Extras<br/>extras by milestone, basket, extras orders"]
        Aftercare["Aftercare<br/>handover, snags and their lifecycle"]
        Notifications["Notifications<br/>reads the Lambda's S3 notifications for My Home"]
    end

    subgraph shared [Shared in HomeBuild.Api]
        tenancy["Tenancy<br/>memberships, tenant context, RLS interceptors"]
        events["DomainEventOutbox<br/>outbox, then SNS and SQS"]
        storage["UploadSigner<br/>S3 pre-signed POST"]
    end

    core["HomeBuild.Payments.Core<br/>use cases and ports"]
    infra["HomeBuild.Payments.Infrastructure<br/>EF Core adapter"]

    Sales -- "ICatalogueQueries" --> Catalogue
    Sales -- "IBuildProgressQueries" --> Construction
    Construction -- "IUnitAvailability" --> Sales
    Payments -- "IUnitPricing → ICatalogueQueries" --> Catalogue
    Payments --> core
    infra --> core
    Payments --> infra
    Construction -. "MilestoneCompleted" .-> events
    events -. "MilestoneCompleted" .-> Payments
    events -. "MilestoneCompleted" .-> Extras
    Extras -- "IReservationQueries" --> Sales
    Payments -- "Stripe webhook: kind=extras → ExtrasCheckout" --> Extras
    Aftercare -- "IReservationQueries" --> Sales
    Aftercare -- "ISiteQueries" --> Construction
    Catalogue --> storage
    Construction --> storage
```
