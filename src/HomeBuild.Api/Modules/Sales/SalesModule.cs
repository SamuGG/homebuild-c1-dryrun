using HomeBuild.Api.Modules.Sales.CancelReservation;
using HomeBuild.Api.Modules.Sales.GetReservation;
using HomeBuild.Api.Modules.Sales.ReserveUnit;

namespace HomeBuild.Api.Modules.Sales;

internal static class SalesModule
{
    public static IServiceCollection AddSalesModule(this IServiceCollection services)
    {
        // Singleton: the in-memory reservations must survive between requests (ConcurrentDictionary, thread-safe).
        // In C3 an EF Core repository is scoped, because its DbContext is per unit of work.
        services.AddSingleton<IReservationRepository, InMemoryReservationRepository>();
        // Keyed singletons: stateless strategies, chosen per development by its DepositStrategy key.
        services.AddKeyedSingleton<IMinimumDepositStrategy, FixedMinimumDeposit>("fixed");
        services.AddKeyedSingleton<IMinimumDepositStrategy, PercentageMinimumDeposit>("percentage");
        return services;
    }

    public static IEndpointRouteBuilder MapSalesModule(this IEndpointRouteBuilder app)
    {
        var sales = app.MapGroup("").WithTags("Sales").RejectDefaultUnitId();
        sales.MapReserveUnit();
        sales.MapGetReservation();
        sales.MapCancelReservation();
        return app;
    }
}
