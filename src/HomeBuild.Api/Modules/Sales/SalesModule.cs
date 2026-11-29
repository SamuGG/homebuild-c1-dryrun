using HomeBuild.Api.Modules.Sales.CancelReservation;
using HomeBuild.Api.Modules.Sales.GetReservation;
using HomeBuild.Api.Modules.Sales.ReserveUnit;

namespace HomeBuild.Api.Modules.Sales;

internal static class SalesModule
{
    public static IServiceCollection AddSalesModule(this IServiceCollection services) =>
        services.AddSingleton<IReservationRepository, InMemoryReservationRepository>();

    public static IEndpointRouteBuilder MapSalesModule(this IEndpointRouteBuilder app)
    {
        var sales = app.MapGroup("").WithTags("Sales").RejectDefaultUnitId();
        sales.MapReserveUnit();
        sales.MapGetReservation();
        sales.MapCancelReservation();
        return app;
    }
}
