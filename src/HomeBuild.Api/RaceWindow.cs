namespace HomeBuild.Api;

/// <summary>
/// C8 Lab 5 Break: an injectable pause at a check-then-act point, to make a race reproducible. Zero unless
/// <c>Diagnostics:RaceWindowMs</c> is set (the race script's instances, a test); never set in production.
/// </summary>
public sealed class RaceWindow(IConfiguration configuration)
{
    private readonly TimeSpan delay = TimeSpan.FromMilliseconds(configuration.GetValue("Diagnostics:RaceWindowMs", 0));

    public Task WidenAsync(CancellationToken cancellationToken) => delay > TimeSpan.Zero ? Task.Delay(delay, cancellationToken) : Task.CompletedTask;
}
