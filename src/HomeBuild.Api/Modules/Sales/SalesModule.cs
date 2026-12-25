using HomeBuild.Api.Modules.Sales.CancelReservation;
using HomeBuild.Api.Modules.Sales.CountAvailableUnits;
using HomeBuild.Api.Modules.Sales.GetDeposit;
using HomeBuild.Api.Modules.Sales.GetMyProgress;
using HomeBuild.Api.Modules.Sales.GetReservation;
using HomeBuild.Api.Modules.Sales.ReserveUnit;
using HomeBuild.Api.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

internal static class SalesModule
{
    public const string Name = "Sales";

    public static IServiceCollection AddSalesModule(this IServiceCollection services, IConfiguration configuration)
    {
        // Scoped (AddDbContext's default): a DbContext is a unit of work per request and isn't thread-safe.
        services.AddDbContext<SalesDbContext>((sp, o) => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "sales"))
            .UseSnakeCaseNamingConvention()
            // App.tenant_id for row-level security, in the transaction each command uses.
            .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>(), sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        // Scoped: it reads through the scoped SalesDbContext.
        services.AddScoped<IUnitAvailability, UnitAvailability>();
        services.AddScoped<IUnitPrices, UnitPrices>();
        services.AddScoped<IReservationQueries, ReservationQueries>();
        services.AddScoped<IReservationConfirmations, ReservationConfirmations>();
        services.AddSingleton<RaceWindow>();
        services.AddSingleton<SalesTelemetry>();
        // Scoped: works through the scoped SalesDbContext.
        services.AddScoped<ReservationExpiry>();
        // One-time expiry schedules on EventBridge Scheduler when Scheduling:QueueArn is set, otherwise in memory.
        // Chosen at resolve time from the options, so a test host's overrides win over a developer's user-secrets.
        services.Configure<SchedulingOptions>(configuration.GetSection("Scheduling"));
        services.AddSingleton<InMemoryReservationSchedules>();
        services.AddSingleton<IReservationSchedules>(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SchedulingOptions>>().Value.UsesAws
            ? ActivatorUtilities.CreateInstance<EventBridgeReservationSchedules>(sp)
            : sp.GetRequiredService<InMemoryReservationSchedules>());
        services.AddScoped<ReservationScheduling>();
        // Keyed singletons: stateless strategies, chosen per development by its DepositStrategy key.
        services.AddKeyedSingleton<IMinimumDepositStrategy, FixedMinimumDeposit>("fixed");
        services.AddKeyedSingleton<IMinimumDepositStrategy, PercentageMinimumDeposit>("percentage");
        return services;
    }

    public static IEndpointRouteBuilder MapSalesModule(this IEndpointRouteBuilder app)
    {
        var sales = app.MapGroup("").WithTags(Name);
        sales.MapCountAvailableUnits();
        sales.MapReserveUnit();
        sales.MapGetReservation();
        sales.MapCancelReservation();
        sales.MapGetDeposit();
        sales.MapGetMyProgress();
        return app;
    }
}