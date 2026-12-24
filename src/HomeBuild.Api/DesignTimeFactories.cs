using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HomeBuild.Api;

/// <summary>
/// Lets <c>dotnet ef</c> (migrations, bundles, scripts) build each context without starting the web host.
/// The connection comes from <c>HOMEBUILD_MIGRATIONS_CONNECTION</c>. EF Core calls these for every command and when a bundle
/// runs, so the variable must be set even where <c>--connection</c> then replaces it.
/// </summary>
internal static class DesignTime
{
    public static string Connection =>
        Environment.GetEnvironmentVariable("HOMEBUILD_MIGRATIONS_CONNECTION")
        ?? throw new InvalidOperationException("HOMEBUILD_MIGRATIONS_CONNECTION is not set: give it the database owner's connection string.");
}

internal sealed class CatalogueDbContextFactory : IDesignTimeDbContextFactory<CatalogueDbContext>
{
    public CatalogueDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<CatalogueDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "catalogue"))
        .UseSnakeCaseNamingConvention().Options);
}

internal sealed class SalesDbContextFactory : IDesignTimeDbContextFactory<SalesDbContext>
{
    public SalesDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<SalesDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "sales"))
        .UseSnakeCaseNamingConvention().Options);
}

internal sealed class TenancyDbContextFactory : IDesignTimeDbContextFactory<HomeBuild.Api.Tenancy.TenancyDbContext>
{
    public HomeBuild.Api.Tenancy.TenancyDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<HomeBuild.Api.Tenancy.TenancyDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "tenancy"))
        .UseSnakeCaseNamingConvention().Options);
}

internal sealed class ConstructionDbContextFactory : IDesignTimeDbContextFactory<HomeBuild.Api.Modules.Construction.ConstructionDbContext>
{
    public HomeBuild.Api.Modules.Construction.ConstructionDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<HomeBuild.Api.Modules.Construction.ConstructionDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "construction"))
        .UseSnakeCaseNamingConvention().Options);
}

internal sealed class PaymentsDbContextFactory : IDesignTimeDbContextFactory<HomeBuild.Payments.Infrastructure.PaymentsDbContext>
{
    public HomeBuild.Payments.Infrastructure.PaymentsDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<HomeBuild.Payments.Infrastructure.PaymentsDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "payments").MigrationsAssembly("HomeBuild.Api"))
        .UseSnakeCaseNamingConvention()
        .Options);
}

internal sealed class IdempotencyDbContextFactory : IDesignTimeDbContextFactory<HomeBuild.Api.Idempotency.IdempotencyDbContext>
{
    public HomeBuild.Api.Idempotency.IdempotencyDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<HomeBuild.Api.Idempotency.IdempotencyDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "idempotency"))
        .UseSnakeCaseNamingConvention().Options);
}

internal sealed class ExtrasDbContextFactory : IDesignTimeDbContextFactory<HomeBuild.Api.Modules.Extras.ExtrasDbContext>
{
    public HomeBuild.Api.Modules.Extras.ExtrasDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<HomeBuild.Api.Modules.Extras.ExtrasDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "extras"))
        .UseSnakeCaseNamingConvention().Options);
}

internal sealed class AftercareDbContextFactory : IDesignTimeDbContextFactory<HomeBuild.Api.Modules.Aftercare.AftercareDbContext>
{
    public HomeBuild.Api.Modules.Aftercare.AftercareDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<HomeBuild.Api.Modules.Aftercare.AftercareDbContext>()
        .UseNpgsql(DesignTime.Connection, o => o.MigrationsHistoryTable("__ef_migrations_history", "aftercare"))
        .UseSnakeCaseNamingConvention().Options);
}