using HomeBuild.Api;
using HomeBuild.Domain;

var builder = WebApplication.CreateBuilder(args);
if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddJsonConsole(); // each log property becomes its own JSON field
}

builder.Services.AddSingleton<UnitStore>();
builder.Services.AddReservationOptions();
var app = builder.Build();

app.MapGet("/developments", () => new[]
{
    new DevelopmentSummary(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"), "Riverside Gardens"),
    new DevelopmentSummary(Guid.Parse("0199a4f0-0000-7000-8000-000000000002"), "Orchard Fields"),
});

app.MapPost("/units/{unitId}/reservations", (string unitId, ReserveRequest request, UnitStore store, ReservationPolicy policy, ILoggerFactory loggers) =>
{
    var logger = loggers.CreateLogger("HomeBuild.Api.Reservations");
    var deposit = new Money(request.Deposit, request.Currency);
    return !UnitId.TryParse(unitId, out var id) || store.Find(id) is not { } unit
        ? Results.NotFound()
        : unit.Reserve(new BuyerId(request.BuyerId), deposit, policy, DateTimeOffset.UtcNow) switch
        {
            Reserved r => Created(logger, unit.Id, r),
            UnitUnavailable u => Conflict(logger, u, deposit),
            DepositRejected d => Unprocessable(logger, unit.Id, d),
        };
});

app.Run();

static IResult Created(ILogger logger, UnitId unitId, Reserved r)
{
    logger.UnitReserved(unitId, r.Reservation.Id, r.Reservation.ExpiresAt);
    return Results.Created($"/reservations/{r.Reservation.Id}", r.Reservation.Id.Value);
}

static IResult Conflict(ILogger logger, UnitUnavailable u, Money deposit)
{
    logger.ReservationRejected(u.UnitId, "unit unavailable", deposit.Amount, deposit.Currency);
    return Results.Conflict();
}

static IResult Unprocessable(ILogger logger, UnitId unitId, DepositRejected d)
{
    logger.ReservationRejected(unitId, "deposit rejected", d.Offered.Amount, d.Offered.Currency);
    return Results.UnprocessableEntity(new { minimum = d.Minimum.Amount });
}

internal sealed record DevelopmentSummary(Guid Id, string Name);

internal sealed record ReserveRequest(Guid BuyerId, decimal Deposit, string Currency);
