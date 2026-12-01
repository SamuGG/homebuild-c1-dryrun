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

[assembly: AssemblyFixture(typeof(HomeBuild.Api.Tests.PostgresFixture))]

namespace HomeBuild.Api.Tests;

/// <summary>
/// C6 Lab 3: one PostgreSQL 19 container per test run (an assembly fixture). Migrations run once, into a template database;
/// tests either get a copy of it (<see cref="NewDatabaseAsync"/>, CREATE DATABASE … TEMPLATE) or share one database that
/// <see cref="ResetSharedAsync"/> truncates and re-seeds (tests in the <see cref="SharedDatabase"/> collection, one at a time).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string Template = "homebuild_template";
    private const string Shared = "homebuild_shared";

    // Every module's tables, in an order the seed copy can insert into; __ef_migrations_history is left alone.
    private static readonly string[] Tables =
        ["catalogue.developments", "catalogue.units", "catalogue.unit_prices", "sales.units", "sales.reservations", "tenancy.tenant_memberships"];

    // One container serves every test class at once, each with its own pools: PostgreSQL's default of 100 connections runs
    // out ("53300: sorry, too many clients already"), so allow more.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:19").WithCommand("-c", "max_connections=500").Build();
    private string _resetSql = "";

    public string SharedConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await CreateDatabaseAsync(Template, template: null);
        // No pooling: CREATE DATABASE … TEMPLATE refuses a template with open sessions ("is being accessed by other users").
        await MigrateAsync(new NpgsqlConnectionStringBuilder(ConnectionTo(Template)) { Pooling = false }.ConnectionString);
        await CreateDatabaseAsync(Shared, Template);
        SharedConnectionString = ConnectionTo(Shared);
        await PrepareResetAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    private string ConnectionTo(string database) => new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database }.ConnectionString;

    private async Task CreateDatabaseAsync(string name, string? template)
    {
        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"" + (template is null ? "" : $" TEMPLATE \"{template}\""), connection);
        await create.ExecuteNonQueryAsync();
    }

    // The fixed seed data (from the migrations, plus the test users' memberships) is copied once into schema test_seed;
    // a reset truncates every module table and copies it back (generated columns are left to PostgreSQL).
    private async Task PrepareResetAsync()
    {
        await using var connection = new NpgsqlConnection(SharedConnectionString);
        await connection.OpenAsync();
        var copies = new List<string>();
        foreach (var table in Tables)
        {
            var (schema, name) = (table.Split('.')[0], table.Split('.')[1]);
            await using var columns = new NpgsqlCommand(
                "SELECT string_agg(quote_ident(column_name), ', ' ORDER BY ordinal_position) FROM information_schema.columns WHERE table_schema = @s AND table_name = @t AND is_generated = 'NEVER'",
                connection);
            columns.Parameters.AddWithValue("s", schema);
            columns.Parameters.AddWithValue("t", name);
            var list = (string)(await columns.ExecuteScalarAsync())!;
            copies.Add($"INSERT INTO {table} ({list}) SELECT {list} FROM test_seed.{schema}_{name};");
        }

        await using var snapshot = new NpgsqlCommand(
            "CREATE SCHEMA test_seed;" + string.Concat(Tables.Select(t => $"CREATE TABLE test_seed.{t.Replace('.', '_')} AS TABLE {t};")), connection);
        await snapshot.ExecuteNonQueryAsync();
        _resetSql = $"TRUNCATE {string.Join(", ", Tables)};" + string.Concat(copies);
    }

    /// <summary>Back to the fixed seed data. As the owner (a superuser here), so row-level security doesn't hide rows.</summary>
    public async Task ResetSharedAsync()
    {
        await using var connection = new NpgsqlConnection(SharedConnectionString);
        await connection.OpenAsync();
        await using var reset = new NpgsqlCommand(_resetSql, connection);
        await reset.ExecuteNonQueryAsync();
    }

    /// <summary>The API over the shared database, freshly reset. For tests in the <see cref="SharedDatabase"/> collection.</summary>
    public async Task<ApiFactory> SharedApiAsync(Action<IWebHostBuilder>? configure = null)
    {
        await ResetSharedAsync();
        return new(SharedConnectionString, await AppConnectionStringAsync(SharedConnectionString), configure);
    }

    /// <summary>A database of its own, copied from the migrated template (no migrations at test time).</summary>
    public async Task<string> NewDatabaseAsync()
    {
        var name = "t" + Guid.NewGuid().ToString("N");
        await CreateDatabaseAsync(name, Template);
        return ConnectionTo(name);
    }

    /// <summary>Only tests migrate in code; the app never does. Runs once per test run, into the template.</summary>
    private static async Task MigrateAsync(string connectionString)
    {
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

/// <summary>C6 Lab 3: tests that share one database run one at a time.</summary>
[CollectionDefinition(nameof(SharedDatabase), DisableParallelization = true)]
public sealed class SharedDatabase;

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
        // C6 Lab 3: [AsBuyer]/[AsStaff] users. The test server keeps the test's execution context, so the handler can see
        // which test is running; tests without the attribute fall through to real JWT validation.
        builder.UseTestServer(o => o.PreserveExecutionContext = true);
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication().AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null);
            services.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(o =>
            {
                o.DefaultScheme = TestAuthHandler.SchemeName;
                o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            });
        });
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
