using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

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

    [Test]
    public async Task A_console_line_written_during_a_trace_carries_its_ID()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.ConfigureOpenTelemetry();
        builder.Services.AddSingleton<ILoggerProvider, FormattedLines>();
        using var host = builder.Build();
        using var trace = new Activity("work").Start();

        Line(host.Services.GetRequiredService<ILogger<TelemetryExportTests>>());

        var lines = host.Services.GetServices<ILoggerProvider>().OfType<FormattedLines>().Single().Written;
        await Assert.That(lines.Single()).Contains(trace.TraceId.ToHexString());
    }

    /// <summary>Formats each line as the console does, with the formatter and scopes the defaults configured.</summary>
    private sealed class FormattedLines(IEnumerable<ConsoleFormatter> formatters, IOptions<ConsoleLoggerOptions> console)
        : ILoggerProvider, ILogger, ISupportExternalScope
    {
        private IExternalScopeProvider? scopes;

        public ConcurrentQueue<string> Written { get; } = [];

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => scopes = scopeProvider;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            using var line = new StringWriter();
            formatters.Single(f => f.Name == console.Value.FormatterName)
                .Write(new LogEntry<TState>(logLevel, "test", eventId, state, exception, formatter), scopes, line);
            Written.Enqueue(line.ToString());
        }

        public void Dispose()
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "One line")]
    private static partial void Line(ILogger logger);
}