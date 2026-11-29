namespace HomeBuild.Domain;

/// <summary>The reservation settings the domain needs, as plain values. The API builds it from validated options.</summary>
public sealed record ReservationPolicy(Money MinimumDeposit, TimeSpan HoldPeriod);
