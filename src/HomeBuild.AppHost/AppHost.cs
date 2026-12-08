// C11 Lab 3: one command runs HomeBuild locally. PostgreSQL replaces C3's compose.yaml; the apps connect as homebuild_app
// (row-level security applies), never as the superuser WithReference(database) would give them.
var builder = DistributedApplication.CreateBuilder(args);

// The app role's password: an AppHost secret in Aspire's secret store (`dotnet aspire secret set Parameters:app-password`),
// passed to migrations and the apps.
var appPassword = builder.AddParameter("app-password", secret: true);

// Cognito (C4): the authority and every client allowed to call the API (the web app and C4's homebuild-dev-tools, which
// Bruno's sign-in uses). Values in appsettings.json under Parameters; they are identifiers, not secrets.
var cognitoIssuer = builder.AddParameter("cognito-issuer");
var cognitoDomain = builder.AddParameter("cognito-domain");
var webClientId = builder.AddParameter("cognito-web-client-id");
var devToolsClientId = builder.AddParameter("cognito-dev-tools-client-id");

// The superuser's password and host port are fixed so the owner connection the journeys' helpers need
// (HOMEBUILD_E2E_OWNER_CONNECTION, docs/testing.md) is stable: port 5432, and the password Aspire keeps in its own secret
// store (`dotnet aspire secret get Parameters:postgres-password`; Aspire 17 reads that store, not dotnet user-secrets).
var postgresPassword = builder.AddParameter("postgres-password", secret: true);
var postgres = builder.AddPostgres("postgres", password: postgresPassword, port: 5432)
    .WithImageTag("19") // as C10's compose.yaml
    .WithDataVolume("homebuild-pgdata")
    .WithLifetime(ContainerLifetime.Persistent);
var database = postgres.AddDatabase("homebuild");

// Valkey joins now and stays unused until C16.
builder.AddValkey("valkey")
    .WithDataVolume("homebuild-valkeydata")
    .WithLifetime(ContainerLifetime.Persistent);

var endpoint = postgres.Resource.PrimaryEndpoint;
var appConnection = ReferenceExpression.Create(
    $"Host={endpoint.Property(EndpointProperty.Host)};Port={endpoint.Property(EndpointProperty.Port)};Database=homebuild;Username=homebuild_app;Password={appPassword}");

// C3's bundles, built for this machine, applied as the owner before anything connects.
var migrations = builder.AddExecutable("migrations", "bash", "../..", "scripts/migrate-local.sh")
    .WithEnvironment("OWNER_CONNECTION", database.Resource.ConnectionStringExpression)
    .WithEnvironment("APP_PASSWORD", appPassword)
    .WaitFor(database);

// Ports earlier courses depend on are pinned here, not left to the launch profiles: the API on 5080 (the web app's
// Api:BaseUrl, stripe listen), the web app on 5266 (Cognito's callback, C5's CORS origin, C8's Payments:WebBaseUrl).
var api = builder.AddDotnetProject("api", "../HomeBuild.Api/HomeBuild.Api.csproj")
    .WithEndpoint("http", e => e.Port = 5080)
    .WithEnvironment("ConnectionStrings__HomeBuild", appConnection)
    .WithEnvironment("Cognito__Issuer", cognitoIssuer)
    .WithEnvironment("Cognito__AllowedClientIds__0", webClientId)
    .WithEnvironment("Cognito__AllowedClientIds__1", devToolsClientId)
    .WaitForCompletion(migrations);

builder.AddDotnetProject("web", "../HomeBuild.Web/HomeBuild.Web.csproj")
    .WithEndpoint("http", e => e.Port = 5266)
    .WithEnvironment("Api__BaseUrl", ReferenceExpression.Create($"{api.GetEndpoint("http")}/"))
    .WithEnvironment("Cognito__Issuer", cognitoIssuer)
    .WithEnvironment("Cognito__Domain", cognitoDomain)
    .WithEnvironment("Cognito__ClientId", webClientId)
    .WaitFor(api);

builder.AddDotnetProject("workers", "../HomeBuild.Workers/HomeBuild.Workers.csproj")
    .WithHttpEndpoint()
    .WithEnvironment("ConnectionStrings__HomeBuild", appConnection)
    .WaitForCompletion(migrations);

builder.Build().Run();