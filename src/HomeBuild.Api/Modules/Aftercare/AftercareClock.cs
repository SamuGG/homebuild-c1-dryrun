namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>
/// C10 Lab 6: the clock the aftercare rules read (the defects cut-off). A keyed <see cref="TimeProvider"/>, not the app's: moving
/// the app's clock would also move token validation. In a Debug build the end-to-end journeys can advance it through
/// <c>/dev/clock</c>; a Release build has neither the adjustable clock nor the endpoint.
/// </summary>
internal static class AftercareClock
{
    public const string Key = "aftercare-rules";

    public static IServiceCollection AddAftercareClock(this IServiceCollection services)
    {
#if DEBUG
        services.AddSingleton(sp => new AdjustableClock(sp.GetRequiredService<TimeProvider>()));
        services.AddKeyedSingleton<TimeProvider>(Key, (sp, _) => sp.GetRequiredService<AdjustableClock>());
#else
        services.AddKeyedSingleton<TimeProvider>(Key, (sp, _) => sp.GetRequiredService<TimeProvider>());
#endif
        return services;
    }

    public static IEndpointRouteBuilder MapAftercareClock(this IEndpointRouteBuilder app)
    {
#if DEBUG
        if (app.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            DevClockEndpoints.Map(app);
        }
#endif
        return app;
    }
}

#if DEBUG
/// <summary>Debug builds only: the app's clock plus an offset the journeys set.</summary>
internal sealed class AdjustableClock(TimeProvider inner) : TimeProvider
{
    private long offsetTicks;

    public TimeSpan Offset => TimeSpan.FromTicks(Interlocked.Read(ref offsetTicks));

    public void Advance(TimeSpan by) => Interlocked.Add(ref offsetTicks, by.Ticks);

    public void Reset() => Interlocked.Exchange(ref offsetTicks, 0);

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow() + Offset;

    public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;
}

/// <summary>Debug builds, Development environment only: unauthenticated, so it must never reach a Release build (a test checks).</summary>
internal static class DevClockEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/dev/clock").WithTags(AftercareModule.Name).ExcludeFromDescription().AllowAnonymous();
        group.MapGet("", (AdjustableClock clock) => Results.Ok(new { now = clock.GetUtcNow(), offset = clock.Offset }));
        group.MapPost("/advance", (int days, AdjustableClock clock) =>
        {
            clock.Advance(TimeSpan.FromDays(days));
            return Results.Ok(new { now = clock.GetUtcNow(), offset = clock.Offset });
        });
        group.MapPost("/reset", (AdjustableClock clock) =>
        {
            clock.Reset();
            return Results.Ok(new { now = clock.GetUtcNow(), offset = clock.Offset });
        });
    }
}
#endif
