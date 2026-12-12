using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ServiceDiscovery;

using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Microsoft.Extensions.Hosting;

// Adds common Aspire services: service discovery, resilience, health checks, and OpenTelemetry.
// This project should be referenced by each service project in your solution.
// To learn more about using this project, see https://aka.ms/aspire/service-defaults
public static class Extensions
{
    private const string ReadinessEndpointPath = "/ready";
    private const string AlivenessEndpointPath = "/alive";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.AddDeployedDefaults(); // C12 Lab 3: first, so the merged connection string is there for every module
        builder.ConfigureOpenTelemetry();

        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Turn on resilience by default
            // C11 Lab 3 (C8): never retry POST, PUT, PATCH or DELETE: the web app's posts for baskets, snags and photos carry
            // no idempotency key, so a retry could act twice. Reads are retried.
            http.AddStandardResilienceHandler(o => o.Retry.DisableForUnsafeHttpMethods());

            // Turn on service discovery by default
            http.AddServiceDiscovery();
        });

        // Uncomment the following to restrict the allowed schemes for service discovery.
        // builder.Services.Configure<ServiceDiscoveryOptions>(options =>
        // {
        //     options.AllowedSchemes = ["https"];
        // });

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddSource("Npgsql") // C11 Lab 3: Npgsql's own ActivitySource, so SQL statements appear in the trace
                    .AddSource("HomeBuild.Messaging") // C11 Lab 6: the outbox relay's and the queue consumers' spans
                    .AddAspNetCoreInstrumentation(tracing =>
                        // Exclude health check requests from tracing
                        tracing.Filter = context =>
                            !context.Request.Path.StartsWithSegments(ReadinessEndpointPath)
                            && !context.Request.Path.StartsWithSegments(AlivenessEndpointPath)
                    )
                    // Uncomment the following line to enable gRPC instrumentation (requires the OpenTelemetry.Instrumentation.GrpcNetClient package)
                    //.AddGrpcClientInstrumentation()
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        if (useOtlpExporter)
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        // Uncomment the following lines to enable the Azure Monitor exporter (requires the Azure.Monitor.OpenTelemetry.AspNetCore package)
        //if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        //{
        //    builder.Services.AddOpenTelemetry()
        //       .UseAzureMonitor();
        //}

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks()
            // Liveness: the process can respond. No dependency check ever goes here: a restart can't fix a database outage,
            // and under ECS or Kubernetes it would restart every container in a loop (C11 Lab 5).
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        // C11 Lab 5: readiness runs on the publisher's schedule, never per probe. Period must be at least one second.
        builder.Services.AddSingleton<ReadinessCache>();
        builder.Services.AddSingleton<IHealthCheckPublisher>(sp => sp.GetRequiredService<ReadinessCache>());
        var health = builder.Configuration.GetSection("Health");
        builder.Services.Configure<HealthCheckPublisherOptions>(o =>
        {
            o.Delay = health.GetValue("Delay", TimeSpan.FromSeconds(1));
            o.Period = health.GetValue("Period", TimeSpan.FromSeconds(10));
            o.Timeout = health.GetValue("Timeout", TimeSpan.FromSeconds(5));
            o.Predicate = r => r.Tags.Contains(ReadinessCache.Tag);
        });

        return builder;
    }

    /// <summary>
    /// C11 Lab 5: <c>/alive</c> (the <c>live</c> checks only) and <c>/ready</c> (the cached readiness report), both anonymous
    /// and outside rate limiting. They're mapped in every environment: the container needs them, and C12 exposes them to the
    /// load balancer's target group only. A probe carries no credentials, so authentication (and C4's membership lookup)
    /// never runs for it.
    /// </summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions { Predicate = r => r.Tags.Contains("live") })
            .AllowAnonymous()
            .DisableRateLimiting();

        app.MapGet(ReadinessEndpointPath, (ReadinessCache readiness) =>
            {
                var report = readiness.Latest;
                var body = new
                {
                    status = report?.Status.ToString() ?? "Starting",
                    checks = report?.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString()),
                };
                return readiness.IsReady ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .AllowAnonymous()
            .DisableRateLimiting()
            .ExcludeFromDescription();

        return app;
    }
}