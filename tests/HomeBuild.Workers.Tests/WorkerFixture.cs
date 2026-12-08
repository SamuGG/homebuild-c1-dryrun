using HomeBuild.Messaging;
using HomeBuild.Workers.Contracts;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Npgsql;

using Testcontainers.PostgreSql;

using TUnit.Core.Interfaces;

namespace HomeBuild.Workers.Tests;

/// <summary>
/// C9 Lab 3: one PostgreSQL container per test session; each test gets its own database copied from a template migrated with
/// the worker's schema (as C6 Lab 3 does for the API), and connects as homebuild_app, so row-level security applies.
/// </summary>
public sealed class WorkerFixture : IAsyncInitializer, IAsyncDisposable
{
    private const string Template = "contracts_template";
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:19").WithCommand("-c", "max_connections=300").Build();
    private readonly string appPassword = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    public async Task InitializeAsync()
    {
        await container.StartAsync();
        await ExecuteAsync(container.GetConnectionString(), $"CREATE DATABASE {Template}");
        var template = Database(Template);
        await using (var db = new ContractsDbContext(Options(template)))
        {
            await db.Database.MigrateAsync();
        }

        await ExecuteAsync(container.GetConnectionString(), $"ALTER ROLE homebuild_app LOGIN PASSWORD '{appPassword}'");
        NpgsqlConnection.ClearAllPools(); // CREATE DATABASE … TEMPLATE needs the template without connections
    }

    public ValueTask DisposeAsync() => container.DisposeAsync();

    /// <summary>A new database; returns the owner's connection (set-up, inspection) and the app role's (the worker's).</summary>
    public async Task<(string Owner, string App)> NewDatabaseAsync()
    {
        var name = "t" + Guid.NewGuid().ToString("N");
        await ExecuteAsync(container.GetConnectionString(), $"CREATE DATABASE \"{name}\" TEMPLATE {Template}");
        var owner = Database(name);
        return (owner, new NpgsqlConnectionStringBuilder(owner) { Username = "homebuild_app", Password = appPassword }.ConnectionString);
    }

    /// <summary>The contract consumer over its own database, the in-memory bus and in-memory documents.</summary>
    internal async Task<ContractWorker> NewWorkerAsync(int processors = 4, IContractDocuments? documents = null, TimeSpan? retryBaseDelay = null,
        ReadinessCache? readiness = null)
    {
        var (owner, app) = await NewDatabaseAsync();
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<ContractsDbContext>(o => o.UseNpgsql(app, n => n.EnableRetryOnFailure()).UseSnakeCaseNamingConvention());
        services.AddSingleton<InMemoryMessageBus>();
        services.AddSingleton<IQueueClient>(sp => sp.GetRequiredService<InMemoryMessageBus>());
        var memory = new InMemoryContractDocuments();
        services.AddSingleton(memory);
        services.AddSingleton(documents ?? memory);
        services.AddSingleton<IOptions<ContractOptions>>(Microsoft.Extensions.Options.Options.Create(new ContractOptions { Processors = processors, RetryBaseDelay = retryBaseDelay ?? TimeSpan.FromSeconds(10) }));
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton(readiness ?? Ready());
        services.AddSingleton<ContractConsumer>();
        return new ContractWorker(services.BuildServiceProvider(), owner);
    }

    /// <summary>C11 Lab 5: a readiness cache that has seen one healthy report, so the consumer receives at once.</summary>
    internal static ReadinessCache Ready()
    {
        var readiness = new ReadinessCache();
        readiness.PublishAsync(new HealthReport(new Dictionary<string, HealthReportEntry>(), TimeSpan.Zero), CancellationToken.None).GetAwaiter().GetResult();
        return readiness;
    }

    private string Database(string name) => new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = name }.ConnectionString;

    private static DbContextOptions<ContractsDbContext> Options(string connectionString) => new DbContextOptionsBuilder<ContractsDbContext>()
        .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "contracts")).UseSnakeCaseNamingConvention().Options;

    internal static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed class ContractWorker(ServiceProvider services, string ownerConnectionString) : IAsyncDisposable
{
    public string OwnerConnectionString { get; } = ownerConnectionString;

    internal ContractConsumer Consumer => services.GetRequiredService<ContractConsumer>();

    internal InMemoryMessageBus Bus => services.GetRequiredService<InMemoryMessageBus>();

    internal InMemoryContractDocuments Documents => services.GetRequiredService<InMemoryContractDocuments>();

    public async Task<long> CountAsync(string table)
    {
        await using var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM contracts.{table}", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public ValueTask DisposeAsync() => services.DisposeAsync();
}