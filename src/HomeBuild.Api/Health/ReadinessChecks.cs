using HomeBuild.Api.Idempotency;
using HomeBuild.Api.Modules.Aftercare;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Extras;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Messaging;
using HomeBuild.Payments.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Health;

/// <summary>
/// C11 Lab 5: what the API needs to do useful work. The database is reachable and every context's migrations are applied
/// (the app never migrates itself, C3); the queues it consumes answer. Each check has a short timeout and runs on the
/// publisher's schedule, so a probe never waits on a dependency. Nothing here is ever tagged for liveness.
/// </summary>
internal static class ReadinessChecks
{
    public static IServiceCollection AddApiReadiness(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddReadinessCheck("database", async (sp, ct) =>
            {
                foreach (var db in Contexts(sp))
                {
                    var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
                    if (pending.Count > 0)
                    {
                        throw new InvalidOperationException($"{db.GetType().Name}: {pending.Count} migration(s) not applied");
                    }
                }
            })
            .AddReadinessCheck("queues", async (sp, ct) =>
            {
                var options = sp.GetRequiredService<IOptions<MessagingOptions>>().Value;
                var queues = sp.GetRequiredService<IQueueClient>();
                // Unset in tests and CI (the in-memory bus): nothing to reach.
                foreach (var queue in new[] { options.PaymentsQueueUrl, options.ExtrasQueueUrl }.Where(q => !string.IsNullOrEmpty(q)))
                {
                    await queues.ApproximateDepthAsync(queue!, ct);
                }
            });
        return services;
    }

    private static IEnumerable<DbContext> Contexts(IServiceProvider sp)
    {
        yield return sp.GetRequiredService<CatalogueDbContext>();
        yield return sp.GetRequiredService<SalesDbContext>();
        yield return sp.GetRequiredService<TenancyDbContext>();
        yield return sp.GetRequiredService<ConstructionDbContext>();
        yield return sp.GetRequiredService<PaymentsDbContext>();
        yield return sp.GetRequiredService<IdempotencyDbContext>();
        yield return sp.GetRequiredService<ExtrasDbContext>();
        yield return sp.GetRequiredService<AftercareDbContext>();
    }
}