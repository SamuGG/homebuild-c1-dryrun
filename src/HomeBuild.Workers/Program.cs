using HomeBuild.Messaging;
using HomeBuild.Workers.Contracts;

using Microsoft.AspNetCore.Builder;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

// C9 Lab 3: the worker host. Its own user-secrets: ConnectionStrings:HomeBuild as homebuild_app (never the owner),
// Messaging:TopicArn and Messaging:RoleArn (homebuild-worker-contracts, to publish ContractIssued from its outbox),
// Contracts:QueueUrl, Contracts:BucketName and Contracts:RoleArn.
// C11 Lab 1: a slim web host (was Host.CreateApplicationBuilder), so the image runs on the aspnet base and answers /alive.
var builder = WebApplication.CreateSlimBuilder(args);
builder.AddServiceDefaults(); // C11 Lab 3
builder.Services.AddHealthChecks();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<ContractOptions>(builder.Configuration.GetSection("Contracts"));
builder.Services.AddDbContext<ContractsDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "contracts"))
    .UseSnakeCaseNamingConvention());
builder.Services.AddMessagingTransport(builder.Configuration);
builder.Services.AddSingleton<InMemoryContractDocuments>();
builder.Services.AddSingleton<IContractDocuments>(sp => string.IsNullOrEmpty(sp.GetRequiredService<IOptions<ContractOptions>>().Value.BucketName)
    ? sp.GetRequiredService<InMemoryContractDocuments>()
    : ActivatorUtilities.CreateInstance<S3ContractDocuments>(sp));

// One BackgroundService per queue, registered as IHostedService singletons (AddHostedService keeps one per type).
builder.Services.AddSingleton<ContractConsumer>();
builder.Services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<ContractConsumer>());
builder.Services.AddOutboxRelay<ContractsDbContext>();
builder.Services.AddSingleton<IHostedService, HomeBuild.Workers.DlqDepthCheck>(); // Lab 4

// Graceful shutdown: in-flight messages finish within this; buffered ones are released at once.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

var app = builder.Build();
app.MapHealthChecks("/alive");
await app.RunAsync();

public partial class Program;