using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>The plot_reference backfill (expand and contract): safe to run again, and it finishes what an earlier run left.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class PlotReferenceBackfillTests(PostgresFixture postgres)
{
    private static readonly string[] Tables = ["catalogue.units", "sales.units"];

    [Test]
    public async Task Running_the_backfill_twice_changes_nothing()
    {
        var connectionString = await postgres.NewDatabaseAsync();
        var cancellation = TestContext.Current!.Execution.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellation);

        // Back to the schema straight after expand (the later Downs put plot_number back as it was), with rows as the version before
        // expand leaves them: plot_number only. Half of them, as if a first run had stopped part-way.
        await MigrateAsync(connectionString, "_ExpandPlotReference", cancellation);
        foreach (var table in Tables)
        {
            await ExecuteAsync(connection, $"UPDATE {table} SET plot_reference = NULL WHERE id IN (SELECT id FROM {table} ORDER BY id LIMIT (SELECT count(*) / 2 FROM {table}))", cancellation);
        }

        await MigrateAsync(connectionString, "_BackfillPlotReference", cancellation);
        var afterFirst = await RowVersionsAsync(connection, cancellation);
        await MigrateAsync(connectionString, "_ExpandPlotReference", cancellation);
        await MigrateAsync(connectionString, "_BackfillPlotReference", cancellation);
        var afterSecond = await RowVersionsAsync(connection, cancellation);

        foreach (var table in Tables)
        {
            await Assert.That(await CountAsync(connection, $"SELECT count(*) FROM {table}", cancellation)).IsGreaterThan(0);
            await Assert.That(await CountAsync(connection, $"SELECT count(*) FROM {table} WHERE plot_reference IS DISTINCT FROM plot_number", cancellation)).IsEqualTo(0);
        }

        // xmin changes whenever a row is written, so equal lists mean the second run updated nothing.
        await Assert.That(afterSecond).IsEquivalentTo(afterFirst);
    }

    /// <summary>Migrates each context to the migration whose name ends with <paramref name="target"/>, or to the latest.</summary>
    private static async Task MigrateAsync(string connectionString, string? target, CancellationToken cancellation)
    {
        await using var catalogue = new CatalogueDbContext(new DbContextOptionsBuilder<CatalogueDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "catalogue")).UseSnakeCaseNamingConvention().Options);
        await MigrateAsync(catalogue, target, cancellation);
        await using var sales = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "sales")).UseSnakeCaseNamingConvention().Options);
        await MigrateAsync(sales, target, cancellation);
    }

    private static async Task MigrateAsync(DbContext context, string? target, CancellationToken cancellation)
    {
        var migration = target is null ? null : context.Database.GetMigrations().Single(m => m.EndsWith(target, StringComparison.Ordinal));
        await context.GetService<IMigrator>().MigrateAsync(migration, cancellation);
    }

    private static async Task<List<string>> RowVersionsAsync(NpgsqlConnection connection, CancellationToken cancellation)
    {
        var versions = new List<string>();
        foreach (var table in Tables)
        {
            await using var select = new NpgsqlCommand($"SELECT id::text || ':' || xmin::text FROM {table} ORDER BY id", connection);
            await using var reader = await select.ExecuteReaderAsync(cancellation);
            while (await reader.ReadAsync(cancellation))
            {
                versions.Add($"{table}:{reader.GetString(0)}");
            }
        }

        return versions;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellation)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellation);
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql, CancellationToken cancellation)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync(cancellation))!;
    }
}