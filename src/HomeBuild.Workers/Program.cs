using HomeBuild.Messaging;
using HomeBuild.Workers.Contracts;

using Microsoft.AspNetCore.Builder;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

// The worker host. Its own user-secrets: ConnectionStrings:HomeBuild as homebuild_app (never the owner),
// Messaging:TopicArn and Messaging:RoleArn (homebuild-worker-contracts, to publish ContractIssued from its outbox),
// Contracts:QueueUrl, Contracts:BucketName and Contracts:RoleArn.
// A slim web host (was Host.CreateApplicationBuilder), so the image runs on the aspnet base and answers /alive.
var builder = WebApplication.CreateSlimBuilder(args);
builder.AddServiceDefaults(); // /alive and /ready
// Ready when the contracts schema is migrated and the queue answers; the consumer waits for it.
builder.Services.AddHealthChecks()
    .AddReadinessCheck("database", async (sp, ct) =>
    {
        var pending = (await sp.GetRequiredService<ContractsDbContext>().Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            throw new InvalidOperationException($"ContractsDbContext: {pending.Count} migration(s) not applied");
        }
    })
    .AddReadinessCheck("queue", (sp, ct) =>
    {
        var queue = sp.GetRequiredService<IOptions<ContractOptions>>().Value.QueueUrl;
        return string.IsNullOrEmpty(queue) ? Task.CompletedTask : sp.GetRequiredService<IQueueClient>().ApproximateDepthAsync(queue, ct);
    });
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
builder.Services.AddSingleton<IHostedService, HomeBuild.Workers.DlqDepthCheck>();

// Graceful shutdown: in-flight messages finish within this; buffered ones are released at once.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

var app = builder.Build();
app.MapDefaultEndpoints();
await app.RunAsync();

public partial class Program;