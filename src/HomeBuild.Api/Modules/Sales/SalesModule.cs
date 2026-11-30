using HomeBuild.Api.Modules.Sales.CancelReservation;
using Microsoft.EntityFrameworkCore;
using HomeBuild.Api.Modules.Sales.GetReservation;
using HomeBuild.Api.Modules.Sales.ReserveUnit;

namespace HomeBuild.Api.Modules.Sales;

internal static class SalesModule
{
    public static IServiceCollection AddSalesModule(this IServiceCollection services, IConfiguration configuration)
    {
        // Scoped (AddDbContext's default): a DbContext is a unit of work per request and isn't thread-safe.
        services.AddDbContext<SalesDbContext>(o => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "sales"))
            .UseSnakeCaseNamingConvention());
        // Scoped: it reads through the scoped SalesDbContext.
        services.AddScoped<IUnitAvailability, UnitAvailability>();
        services.AddScoped<IReservationQueries, ReservationQueries>();
        // Scoped: works through the scoped SalesDbContext.
        services.AddScoped<ReservationExpiry>();
        // Keyed singletons: stateless strategies, chosen per development by its DepositStrategy key.
        services.AddKeyedSingleton<IMinimumDepositStrategy, FixedMinimumDeposit>("fixed");
        services.AddKeyedSingleton<IMinimumDepositStrategy, PercentageMinimumDeposit>("percentage");
        return services;
    }

    public static IEndpointRouteBuilder MapSalesModule(this IEndpointRouteBuilder app)
    {
        var sales = app.MapGroup("").WithTags("Sales");
        sales.MapReserveUnit();
        sales.MapGetReservation();
        sales.MapCancelReservation();
        return app;
    }
}
