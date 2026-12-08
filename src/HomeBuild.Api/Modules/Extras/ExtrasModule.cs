using HomeBuild.Api.Tenancy;
using HomeBuild.Messaging;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>
/// C10 Lab 1: extras a development offers, opened and closed by milestones. Replaces C7's in-memory stub and its in-process
/// handler: Extras now learns progress only from <c>MilestoneCompleted</c> on its own queue.
/// </summary>
internal static class ExtrasModule
{
    public const string Name = "Extras";

    public static IServiceCollection AddExtrasModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ExtrasDbContext>((sp, o) => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", ExtrasDbContext.Schema))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>(),
                sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        services.AddScoped<ExtrasCheckout>(); // C10 Lab 2
        services.AddOutboxRelay<ExtrasDbContext>();
        services.AddSingleton<ExtrasConsumer>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<ExtrasConsumer>());
        return services;
    }
}