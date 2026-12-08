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

using TUnit.Core.Interfaces;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C6 Lab 3: one PostgreSQL 19 container per test session, shared by every test class through
/// <c>[ClassDataSource&lt;PostgresFixture&gt;(Shared = SharedType.PerTestSession)]</c>. Migrations run once, into a template
/// database; each test gets its own copy (<see cref="NewDatabaseAsync"/>, CREATE DATABASE … TEMPLATE), so tests run in
/// parallel without sharing data.
/// </summary>
public sealed class PostgresFixture : IAsyncInitializer, IAsyncDisposable
{
    private const string Template = "homebuild_template";

    // Every test class at once, each test with its own database and pools: PostgreSQL's default of 100 connections runs
    // out ("53300: sorry, too many clients already"), so allow more.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:19").WithCommand("-c", "max_connections=500").Build();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await CreateDatabaseAsync(Template, template: null);
        // No pooling: CREATE DATABASE … TEMPLATE refuses a template with open sessions ("is being accessed by other users").
        await MigrateAsync(new NpgsqlConnectionStringBuilder(ConnectionTo(Template)) { Pooling = false }.ConnectionString);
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
        await using var construction = new HomeBuild.Api.Modules.Construction.ConstructionDbContext(new DbContextOptionsBuilder<HomeBuild.Api.Modules.Construction.ConstructionDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "construction")).UseSnakeCaseNamingConvention().Options);
        await construction.Database.MigrateAsync();
        await using var payments = new HomeBuild.Payments.Infrastructure.PaymentsDbContext(new DbContextOptionsBuilder<HomeBuild.Payments.Infrastructure.PaymentsDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "payments").MigrationsAssembly("HomeBuild.Api")).UseSnakeCaseNamingConvention().Options);
        await payments.Database.MigrateAsync();
        await using var idempotency = new HomeBuild.Api.Idempotency.IdempotencyDbContext(new DbContextOptionsBuilder<HomeBuild.Api.Idempotency.IdempotencyDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "idempotency")).UseSnakeCaseNamingConvention().Options);
        await idempotency.Database.MigrateAsync();
        await using var extras = new HomeBuild.Api.Modules.Extras.ExtrasDbContext(new DbContextOptionsBuilder<HomeBuild.Api.Modules.Extras.ExtrasDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "extras")).UseSnakeCaseNamingConvention().Options);
        await extras.Database.MigrateAsync(); // C10 Lab 1
        await using var aftercare = new HomeBuild.Api.Modules.Aftercare.AftercareDbContext(new DbContextOptionsBuilder<HomeBuild.Api.Modules.Aftercare.AftercareDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", "aftercare")).UseSnakeCaseNamingConvention().Options);
        await aftercare.Database.MigrateAsync(); // C10 Lab 3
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
            // C8 Lab 1: no test sees a real Stripe key; IStripeClient is replaced by StubStripe where a test needs it.
            ["Payments:SecretKey"] = "",
            ["Payments:PublishableKey"] = "",
            ["Payments:WebhookSecret"] = "",
            ["Payments:WebBaseUrl"] = "https://web.homebuild.test/",
        }));
        // C9 Lab 2: the API's user-secrets reach the test host too. Without these, a developer's real topic got every test's
        // events (two test MilestoneCompleted messages reached homebuild-payments). Tests use the in-memory bus; real AWS
        // tests opt in and build their own clients. As settings, not the collection above, so a test's own UseSetting wins.
        foreach (var key in new[] { "Messaging:TopicArn", "Messaging:RoleArn", "Messaging:PaymentsQueueUrl", "Messaging:ExtrasQueueUrl", "Storage:BucketName", "Storage:UploadRoleArn",
            "Scheduling:QueueUrl", "Scheduling:QueueArn", "Scheduling:SchedulerRoleArn" })
        {
            builder.UseSetting(key, "");
        }

        // C9 Lab 2: the outbox relays poll every second. In every test host at once they held pooled connections past
        // max_connections (53300) and showed up in tests that count commands, so they are off unless a test turns them on
        // (OutboxTests.RelayOn) to follow a message end to end.
        builder.UseSetting("Messaging:RelayEnabled", "false");

        // C11 Lab 5: the readiness checks run on a schedule and query every schema's migration history; in a test that
        // counts commands they showed up (CI: "8 queries"). Not within a test's lifetime unless it sets its own (HealthTests).
        builder.UseSetting("Health:Delay", "01:00:00");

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

    /// <summary>C8 Lab 3: like a well-behaved client, every POST gets a fresh Idempotency-Key unless the test sets one (or opts out).</summary>

    public new HttpClient CreateClient() => CreateClient(ClientOptions);

    public new HttpClient CreateClient(WebApplicationFactoryClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        // CreateDefaultClient still runs ConfigureClient below (tenant header, default token).
        return CreateDefaultClient(options.BaseAddress, new IdempotencyKeys());
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", HomeBuild.Api.Tenancy.Tenants.Demo.ToString());
        // C4 Lab 3: clients are signed in as a sales agent unless a test sets its own Authorization header.
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Access("sales-agent"));
    }
}

/// <summary>C8 Lab 3: adds a fresh Idempotency-Key to each POST that has none, unless <see cref="Omit"/> is set on the request.</summary>
public sealed class IdempotencyKeys : DelegatingHandler
{
    public static readonly HttpRequestOptionsKey<bool> Omit = new("omit-idempotency-key");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Post && !request.Headers.Contains("Idempotency-Key") && !request.Options.TryGetValue(Omit, out _))
        {
            request.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
        }

        return base.SendAsync(request, cancellationToken);
    }
}