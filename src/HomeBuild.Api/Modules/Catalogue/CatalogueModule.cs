using HomeBuild.Api.Modules.Catalogue.GetDevelopment;
using HomeBuild.Api.Modules.Catalogue.GetUnit;
using HomeBuild.Api.Modules.Catalogue.ListDevelopments;
using HomeBuild.Api.Modules.Catalogue.ListUnits;

namespace HomeBuild.Api.Modules.Catalogue;

internal static class CatalogueModule
{
    public static IServiceCollection AddCatalogueModule(this IServiceCollection services)
    {
        // Singleton: the in-memory store must outlive requests, or every request would see a fresh seed. Right for
        // memory; wrong for EF Core in C3, where a DbContext is a unit of work (not thread-safe), so it's scoped.
        services.AddSingleton<ICatalogueRepository, InMemoryCatalogueRepository>();
        // Singleton: stateless, and depends only on the singleton repository.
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
