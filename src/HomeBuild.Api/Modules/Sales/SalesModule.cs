using HomeBuild.Api.Modules.Sales.ReserveUnit;

namespace HomeBuild.Api.Modules.Sales;

internal static class SalesModule
{
    public static IServiceCollection AddSalesModule(this IServiceCollection services) => services;

    public static IEndpointRouteBuilder MapSalesModule(this IEndpointRouteBuilder app)
    {
        var sales = app.MapGroup("").WithTags("Sales");
        sales.MapReserveUnit();
        return app;
    }
}
