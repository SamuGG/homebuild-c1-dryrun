using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 1: one PostgreSQL 19 container per test class; each API factory gets its own migrated database.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:19").Build();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>A fresh database with both modules' migrations applied (only tests migrate in code; the app never does).</summary>
    public async Task<string> NewDatabaseAsync()
    {
        var name = "t" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name }.ConnectionString;
        await using var catalogue = new CatalogueDbContext(new DbContextOptionsBuilder<CatalogueDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "catalogue")).UseSnakeCaseNamingConvention().Options);
        await catalogue.Database.MigrateAsync();
        await using var sales = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "sales")).UseSnakeCaseNamingConvention().Options);
        await sales.Database.MigrateAsync();
        await using var tenancy = new HomeBuild.Api.Tenancy.TenancyDbContext(new DbContextOptionsBuilder<HomeBuild.Api.Tenancy.TenancyDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "tenancy")).UseSnakeCaseNamingConvention().Options);
        await tenancy.Database.MigrateAsync();
        // C4 Lab 5: the test users' memberships, all in the demo tenant.
        tenancy.Memberships.AddRange(TestTokens.Members.Select(sub => new HomeBuild.Api.Tenancy.TenantMembership { Sub = sub, TenantId = HomeBuild.Api.Tenancy.Tenants.Demo }));
        await tenancy.SaveChangesAsync();
        return connectionString;
    }

    // C3 Lab 7: the API runs as homebuild_app, which owns nothing, so row-level security applies to it. The migration creates the
    // role NOLOGIN; the test gives it LOGIN and a password made up here (the role is cluster-wide, so once per container).
    private readonly string _appPassword = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
    private readonly SemaphoreSlim _appLogin = new(1, 1);
    private bool _appLoginReady;

    /// <summary>The same database, as the app role.</summary>
    public async Task<string> AppConnectionStringAsync(string connectionString)
    {
        await _appLogin.WaitAsync();
        try
        {
            if (!_appLoginReady)
            {
                await using var connection = new NpgsqlConnection(_container.GetConnectionString());
                await connection.OpenAsync();
                await using var login = new NpgsqlCommand($"ALTER ROLE homebuild_app LOGIN PASSWORD '{_appPassword}'", connection);
                await login.ExecuteNonQueryAsync();
                _appLoginReady = true;
            }
        }
        finally
        {
            _appLogin.Release();
        }

        return new NpgsqlConnectionStringBuilder(connectionString) { Username = "homebuild_app", Password = _appPassword }.ConnectionString;
    }

    public async Task<ApiFactory> NewApiAsync(Action<IWebHostBuilder>? configure = null)
    {
        var connectionString = await NewDatabaseAsync();
        return new(connectionString, await AppConnectionStringAsync(connectionString), configure);
    }
}

/// <summary>The API over its own database, connected as homebuild_app; clients send the demo tenant unless told otherwise.</summary>
public sealed class ApiFactory(string connectionString, string appConnectionString, Action<IWebHostBuilder>? configure = null) : WebApplicationFactory<Program>
{
    /// <summary>The owner's connection (a superuser here, so it bypasses RLS): for setting up and inspecting data.</summary>
    public string ConnectionString { get; } = connectionString;

    /// <summary>The app role's connection, which the API uses.</summary>
    public string AppConnectionString { get; } = appConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:HomeBuild"] = AppConnectionString,
            ["Cognito:AllowedClientIds:0"] = TestTokens.ClientId,
        }));
        // C4 Lab 3: validate tokens from the test issuer instead of Cognito's (no metadata download).
        builder.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            o.Authority = null;
            o.Configuration = new OpenIdConnectConfiguration { Issuer = TestTokens.Issuer };
            o.Configuration.SigningKeys.Add(TestTokens.Key);
            o.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
            o.TokenValidationParameters.IssuerSigningKey = TestTokens.Key;
        }));
        configure?.Invoke(builder);
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", HomeBuild.Api.Tenancy.Tenants.Demo.ToString());
        // C4 Lab 3: clients are signed in as a sales agent unless a test sets its own Authorization header.
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Access("sales-agent"));
    }
}
