using HomeBuild.Api.Modules.Catalogue.GetDevelopment;
using HomeBuild.Api.Modules.Catalogue.GetUnit;
using HomeBuild.Api.Modules.Catalogue.ListDevelopments;
using HomeBuild.Api.Modules.Catalogue.ListUnits;

namespace HomeBuild.Api.Modules.Catalogue;

internal static class CatalogueModule
{
    public static IServiceCollection AddCatalogueModule(this IServiceCollection services)
    {
        services.AddSingleton<ICatalogueRepository, InMemoryCatalogueRepository>();
        services.AddSingleton<ICatalogueQueries, CatalogueQueries>();
        return services;
    }

    public static IEndpointRouteBuilder MapCatalogueModule(this IEndpointRouteBuilder app)
    {
        var catalogue = app.MapGroup("").WithTags("Catalogue").RejectDefaultUnitId();
        catalogue.MapListDevelopments();
        catalogue.MapGetDevelopment();
        catalogue.MapListUnits();
        catalogue.MapGetUnit();
        return app;
    }
}
