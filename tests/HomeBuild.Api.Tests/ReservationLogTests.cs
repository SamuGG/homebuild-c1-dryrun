using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace HomeBuild.Api.Tests;

[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ReservationLogTests(PostgresFixture postgres)
{
    private const string Url = "/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations";

    private Task<ApiFactory> NewFactory() => postgres.NewApiAsync(b => b.ConfigureServices(s => s.AddFakeLogging()));

    [Test]
    public async Task Unit_reserved_is_logged_with_UnitId_and_ReservationId_properties(CancellationToken cancellationToken)
    {
        using var factory = await NewFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Url, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, cancellationToken);

        var record = (await Assert.That(factory.Services.GetRequiredService<FakeLogCollector>().GetSnapshot().Where(r => r.Id.Id == 1001)).HasSingleItem());
        await Assert.That(record.Level).IsEqualTo(LogLevel.Information);
        await Assert.That(record.GetStructuredStateValue("UnitId")).IsEqualTo("0199a4f0-0000-7000-8001-000000000001");
        await Assert.That(Guid.TryParse(record.GetStructuredStateValue("ReservationId"), out _)).IsTrue();
    }

    [Test]
    public async Task Rejected_reservation_is_logged_at_Information_with_reason(CancellationToken cancellationToken)
    {
        using var factory = await NewFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Url, new { buyerId = Guid.CreateVersion7(), deposit = 10m, currency = "GBP" }, cancellationToken);

        var record = (await Assert.That(factory.Services.GetRequiredService<FakeLogCollector>().GetSnapshot().Where(r => r.Id.Id == 1002)).HasSingleItem());
        await Assert.That(record.Level).IsEqualTo(LogLevel.Information);
        await Assert.That(record.GetStructuredStateValue("Reason")).IsEqualTo("deposit rejected");
    }
}
