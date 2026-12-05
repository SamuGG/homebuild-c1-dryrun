using HomeBuild.Api.Tenancy;
using HomeBuild.Api.Modules.Catalogue.GetDevelopment;
using HomeBuild.Api.Modules.Catalogue.GetDevelopmentPage;
using Microsoft.EntityFrameworkCore;
using HomeBuild.Api.Modules.Catalogue.EditUnit;
using HomeBuild.Api.Modules.Catalogue.ListPriceChanges;
using HomeBuild.Api.Modules.Catalogue.FloorPlans;
using HomeBuild.Api.Modules.Catalogue.GetUnit;
using HomeBuild.Api.Modules.Catalogue.ListDevelopments;
using HomeBuild.Api.Modules.Catalogue.ListUnits;
using HomeBuild.Api.Modules.Catalogue.ManageDevelopments;
using HomeBuild.Api.Modules.Catalogue.SearchUnits;

namespace HomeBuild.Api.Modules.Catalogue;

internal static class CatalogueModule
{
    public const string Name = "Catalogue";

    public static IServiceCollection AddCatalogueModule(this IServiceCollection services, IConfiguration configuration)
    {
        // Scoped (AddDbContext's default): a DbContext is a unit of work per request and isn't thread-safe.
        services.AddDbContext<CatalogueDbContext>((sp, o) => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "catalogue"))
            .UseSnakeCaseNamingConvention()
            // C3 Lab 7: app.tenant_id for row-level security, in the transaction each command uses.
            .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>(), sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        // Scoped: it reads through the scoped CatalogueDbContext.
        services.AddScoped<ICatalogueQueries, CatalogueQueries>();
        // Singleton: holds the assumed role's S3 client until its credentials near expiry (C5 Lab 7).
        services.AddSingleton<FloorPlanStorage>();
        services.AddSingleton(TimeProvider.System);
        // Singleton: it only wraps a protector, which is thread-safe.
        services.AddDataProtection();
        services.AddSingleton<UnitsCursor>();
        return services;
    }

    public static IEndpointRouteBuilder MapCatalogueModule(this IEndpointRouteBuilder app)
    {
        var catalogue = app.MapGroup("").WithTags(Name);
        catalogue.MapListDevelopments();
        catalogue.MapGetDevelopment();
        catalogue.MapListUnits();
        catalogue.MapGetUnit();
        catalogue.MapSearchUnits();
        catalogue.MapGetDevelopmentPage();
        catalogue.MapManageDevelopments();
        catalogue.MapEditUnit();
        catalogue.MapListPriceChanges();
        catalogue.MapFloorPlans();
        return app;
    }
}
