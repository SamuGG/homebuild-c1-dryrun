using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Tests;

public sealed class LifetimeTests
{
    // A singleton that captures a scoped service: the bug scope validation exists to catch.
    private sealed class CapturesSnapshot(IOptionsSnapshot<ReservationOptions> options)
    {
        public ReservationOptions Options => options.Value;
    }

    [Fact]
    public void Singleton_depending_on_scoped_service_fails_at_startup()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Reservation:HoldPeriod"] = "7.00:00:00",
            ["Reservation:MinimumDeposit"] = "1000",
            ["Reservation:Currency"] = "GBP",
        });
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));
        builder.Services.AddReservationOptions();
        builder.Services.AddSingleton<CapturesSnapshot>();

        var error = Assert.Throws<AggregateException>(() => builder.Build());

        TestContext.Current.TestOutputHelper?.WriteLine(error.Message);
        Assert.Contains("IOptionsSnapshot", error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(CapturesSnapshot), error.Message, StringComparison.Ordinal);
    }

    // The API's own Program turns validation on; the factory building it at all proves every registration is valid.
    [Fact]
    public void Container_builds_with_scope_validation_on()
    {
        using var factory = new WebApplicationFactory<Program>();

        Assert.NotNull(factory.Services.GetRequiredService<HomeBuild.Domain.ReservationPolicy>());
    }

    // Orchard Fields uses "percentage": plot 1 costs 310 000, so the minimum is 15 500, not the configured 1 000.
    [Fact]
    public async Task Development_with_percentage_deposit_uses_percentage_strategy()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        const string orchardPlot1 = "/v1/units/0199a4f0-0000-7000-8001-000000000004/reservations";

        using var low = await client.PostAsJsonAsync(orchardPlot1, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);
        using var enough = await client.PostAsJsonAsync(orchardPlot1, new { buyerId = Guid.CreateVersion7(), deposit = 15_500m, currency = "GBP" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, low.StatusCode);
        using var problem = JsonDocument.Parse(await low.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(15_500m, problem.RootElement.GetProperty("minimum").GetDecimal());
        Assert.Equal(HttpStatusCode.Created, enough.StatusCode);
    }
}
