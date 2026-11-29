using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace HomeBuild.Api.Tests;

public sealed class ReservationLogTests
{
    private const string Url = "/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations";

    // A new factory per test: the seeded unit lives in a singleton, and each test needs it available.
    private static WebApplicationFactory<Program> NewFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureServices(s => s.AddFakeLogging()));

    private static FakeLogRecord Single(FakeLogCollector logs, int eventId) =>
        Assert.Single(logs.GetSnapshot(), r => r.Id.Id == eventId);

    [Fact]
    public async Task Unit_reserved_is_logged_with_UnitId_and_ReservationId_properties()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Url, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);

        var record = Single(factory.Services.GetRequiredService<FakeLogCollector>(), 1001);
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Equal("0199a4f0-0000-7000-8001-000000000001", record.GetStructuredStateValue("UnitId"));
        Assert.True(Guid.TryParse(record.GetStructuredStateValue("ReservationId"), out _));
    }

    [Fact]
    public async Task Rejected_reservation_is_logged_at_Information_with_reason()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Url, new { buyerId = Guid.CreateVersion7(), deposit = 10m, currency = "GBP" }, TestContext.Current.CancellationToken);

        var record = Single(factory.Services.GetRequiredService<FakeLogCollector>(), 1002);
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Equal("deposit rejected", record.GetStructuredStateValue("Reason"));
    }
}
