using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeBuild.Api.Tests;

/// <summary>What the service defaults send over OpenTelemetry, received by a real endpoint.</summary>
public sealed partial class TelemetryExportTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Logs_are_exported_only_when_asked(bool exportLogs, CancellationToken cancellationToken)
    {
        var received = new ConcurrentBag<string>();
        var receiverBuilder = WebApplication.CreateSlimBuilder();
        await using var receiver = receiverBuilder.Build();
        receiver.Urls.Add("http://127.0.0.1:0");
        receiver.MapPost("/v1/{signal}", (string signal) => received.Add(signal));
        await receiver.StartAsync(cancellationToken);
        var address = receiver.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = address,
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
            ["Telemetry:ExportLogs"] = exportLogs.ToString(),
        });
        builder.ConfigureOpenTelemetry();
        using (var host = builder.Build())
        {
            await host.StartAsync(cancellationToken);
            using (var source = new ActivitySource("HomeBuild.ExportTest"))
            {
                source.StartActivity("work")?.Dispose();
            }

            Line(host.Services.GetRequiredService<ILogger<TelemetryExportTests>>());
            await host.StopAsync(cancellationToken);
        } // Disposing the providers sends what they still hold.

        await Assert.That(received).Contains("traces");
        await Assert.That(received).Contains("metrics");
        await Assert.That(received.Contains("logs")).IsEqualTo(exportLogs);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "One line")]
    private static partial void Line(ILogger logger);
}