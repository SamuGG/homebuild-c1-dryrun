using HomeBuild.Api.Modules.Construction.GetBoard;
using HomeBuild.Api.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 1: build progress per unit (the BuildProgress aggregate) and the staff board.</summary>
internal static class ConstructionModule
{
    public const string Name = "Construction";

    public static IServiceCollection AddConstructionModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ConstructionDbContext>((sp, o) => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "construction"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        services.AddScoped<IBuildProgressQueries, BuildProgressQueries>();
        return services;
    }

    public static IEndpointRouteBuilder MapConstructionModule(this IEndpointRouteBuilder app)
    {
        var construction = app.MapGroup("").WithTags(Name);
        construction.MapGetBoard();
        return app;
    }
}
