using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace HomeBuild.Api.Tests;

public sealed class ReservationLogTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Url = "/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations";

    private Task<ApiFactory> NewFactory() => postgres.NewApiAsync(b => b.ConfigureServices(s => s.AddFakeLogging()));

    [Fact]
    public async Task Unit_reserved_is_logged_with_UnitId_and_ReservationId_properties()
    {
        using var factory = await NewFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Url, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);

        var record = Assert.Single(factory.Services.GetRequiredService<FakeLogCollector>().GetSnapshot(), r => r.Id.Id == 1001);
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Equal("0199a4f0-0000-7000-8001-000000000001", record.GetStructuredStateValue("UnitId"));
        Assert.True(Guid.TryParse(record.GetStructuredStateValue("ReservationId"), out _));
    }

    [Fact]
    public async Task Rejected_reservation_is_logged_at_Information_with_reason()
    {
        using var factory = await NewFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Url, new { buyerId = Guid.CreateVersion7(), deposit = 10m, currency = "GBP" }, TestContext.Current.CancellationToken);

        var record = Assert.Single(factory.Services.GetRequiredService<FakeLogCollector>().GetSnapshot(), r => r.Id.Id == 1002);
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Equal("deposit rejected", record.GetStructuredStateValue("Reason"));
    }
}
