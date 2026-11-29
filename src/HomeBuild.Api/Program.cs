using HomeBuild.Domain;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<UnitStore>();
var app = builder.Build();

// Lab 3: constants for now; Lab 4 turns them into settings.
var MinimumDeposit = new Money(500m, "GBP");
var HoldPeriod = TimeSpan.FromDays(7);

app.MapGet("/developments", () => new[]
{
    new DevelopmentSummary(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"), "Riverside Gardens"),
    new DevelopmentSummary(Guid.Parse("0199a4f0-0000-7000-8000-000000000002"), "Orchard Fields"),
});

app.MapPost("/units/{unitId}/reservations", (string unitId, ReserveRequest request, UnitStore store) =>
    !UnitId.TryParse(unitId, out var id) || store.Find(id) is not { } unit
        ? Results.NotFound()
        : unit.Reserve(new BuyerId(request.BuyerId), new Money(request.Deposit, request.Currency),
                       MinimumDeposit, HoldPeriod, DateTimeOffset.UtcNow) switch
        {
            Reserved r => Results.Created($"/reservations/{r.Reservation.Id}", r.Reservation.Id.Value),
            UnitUnavailable => Results.Conflict(),
            DepositRejected d => Results.UnprocessableEntity(new { minimum = d.Minimum.Amount }),
        });

app.Run();

internal sealed record DevelopmentSummary(Guid Id, string Name);

internal sealed record ReserveRequest(Guid BuyerId, decimal Deposit, string Currency);
