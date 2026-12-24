using HomeBuild.ServiceDefaults;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// The latest readiness report. The health check publisher runs the checks tagged <c>ready</c> on its own
/// schedule (<see cref="HealthCheckPublisherOptions"/>) and stores the report here; <c>/ready</c> and the queue consumers read
/// it, so a probe never runs a dependency check itself.
/// </summary>
public sealed class ReadinessCache : IHealthCheckPublisher
{
    public const string Tag = "ready";

    private volatile HealthReport? _latest;

    /// <summary>Null until the first run of the checks.</summary>
    public HealthReport? Latest => _latest;

    /// <summary>Ready only after a run with no unhealthy check (degraded still serves).</summary>
    public bool IsReady => _latest is { Status: not HealthStatus.Unhealthy };

    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        _latest = report;
        return Task.CompletedTask;
    }

    /// <summary>Returns once ready; checks once a second (the publisher's period is at least that).</summary>
    public async Task WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        while (!IsReady)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }
}

public static class ReadinessExtensions
{
    /// <summary>Two seconds: a dependency that doesn't answer by then counts as down, and the probe isn't kept waiting.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A readiness check: healthy when <paramref name="probe"/> completes within <paramref name="timeout"/>, unhealthy when
    /// it throws or runs out of time. It runs in its own scope (DbContexts are scoped) and never in liveness.
    /// </summary>
    public static IHealthChecksBuilder AddReadinessCheck(this IHealthChecksBuilder builder, string name,
        Func<IServiceProvider, CancellationToken, Task> probe, TimeSpan? timeout = null) =>
        builder.Add(new HealthCheckRegistration(name, sp => new ProbeCheck(sp.GetRequiredService<IServiceScopeFactory>(), probe),
            HealthStatus.Unhealthy, [ReadinessCache.Tag], timeout ?? DefaultTimeout));

    private sealed class ProbeCheck(IServiceScopeFactory scopes, Func<IServiceProvider, CancellationToken, Task> probe) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            using var poll = QuietPolls.StartPoll("readiness");
            await using var scope = scopes.CreateAsyncScope();
            await probe(scope.ServiceProvider, cancellationToken);
            return HealthCheckResult.Healthy();
        }
    }
}