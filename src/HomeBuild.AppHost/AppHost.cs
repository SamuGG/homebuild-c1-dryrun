// C11 Lab 3: one command runs HomeBuild locally. PostgreSQL replaces C3's compose.yaml; the apps connect as homebuild_app
// (row-level security applies), never as the superuser WithReference(database) would give them.
var builder = DistributedApplication.CreateBuilder(args);

// The app role's password: an AppHost secret (user-secrets Parameters:app-password), passed to migrations and the apps.
var appPassword = builder.AddParameter("app-password", secret: true);

// Cognito (C4): the authority and every client allowed to call the API (the web app and C4's homebuild-dev-tools, which
// Bruno's sign-in uses). Values in appsettings.json under Parameters; they are identifiers, not secrets.
var cognitoIssuer = builder.AddParameter("cognito-issuer");
var cognitoDomain = builder.AddParameter("cognito-domain");
var webClientId = builder.AddParameter("cognito-web-client-id");
var devToolsClientId = builder.AddParameter("cognito-dev-tools-client-id");

var postgres = builder.AddPostgres("postgres")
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

// Ports earlier courses depend on come from each project's launch profile: the API on 5080 (the web app's Api:BaseUrl,
// stripe listen), the web app on 5266 (Cognito's callback, C5's CORS origin, C8's Payments:WebBaseUrl).
var api = builder.AddDotnetProject("api", "../HomeBuild.Api/HomeBuild.Api.csproj")
    .WithEnvironment("ConnectionStrings__HomeBuild", appConnection)
    .WithEnvironment("Cognito__Issuer", cognitoIssuer)
    .WithEnvironment("Cognito__AllowedClientIds__0", webClientId)
    .WithEnvironment("Cognito__AllowedClientIds__1", devToolsClientId)
    .WaitForCompletion(migrations);

builder.AddDotnetProject("web", "../HomeBuild.Web/HomeBuild.Web.csproj")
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