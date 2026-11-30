using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>Reservation outcomes, event IDs 1000 to 1099. Properties are IDs and amounts, never names or email addresses.</summary>
internal static partial class ReservationLog
{
    [LoggerMessage(EventId = 1001, Level = LogLevel.Information,
        Message = "Unit {UnitId} reserved as {ReservationId}, expires {ExpiresAt}")]
    public static partial void UnitReserved(
        this ILogger logger, UnitId unitId, ReservationId reservationId, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information,
        Message = "Reservation of unit {UnitId} rejected: {Reason}, deposit {DepositAmount} {Currency}")]
    public static partial void ReservationRejected(
        this ILogger logger, UnitId unitId, string reason, decimal depositAmount, string currency);

    // Nothing expires a reservation yet; C9's scheduled expiry calls this.
    [LoggerMessage(EventId = 1003, Level = LogLevel.Information,
        Message = "Reservation {ReservationId} expired at {ExpiredAt}")]
    public static partial void ReservationExpired(
        this ILogger logger, ReservationId reservationId, DateTimeOffset expiredAt);
}
