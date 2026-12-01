using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Tests;

[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class LifetimeTests(PostgresFixture postgres)
{
    // A singleton that captures a scoped service: the bug scope validation exists to catch.
    private sealed class CaptiveHolder(IOptionsSnapshot<ReservationOptions> options)
    {
        public ReservationOptions Options => options.Value;
    }

    [Test]
    public async Task Singleton_depending_on_scoped_service_fails_at_startup()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Reservation:HoldPeriod"] = "7.00:00:00",
            ["Reservation:MinimumDeposit"] = "1000",
            ["Reservation:Currency"] = "GBP",
        });
        builder.ConfigureContainer(new DefaultServiceProviderFactory(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));
        builder.Services.AddReservationOptions();
        builder.Services.AddSingleton<CaptiveHolder>();

        var error = (await Assert.That(() => builder.Build()).ThrowsExactly<AggregateException>())!;

        await Assert.That(error.Message).Contains("IOptionsSnapshot");
        await Assert.That(error.Message).Contains(nameof(CaptiveHolder));
    }

    [Test]
    public async Task Container_builds_with_scope_validation_on()
    {
        using var factory = await postgres.NewApiAsync();

        await Assert.That(factory.Services.GetRequiredService<HomeBuild.Domain.ReservationPolicy>()).IsNotNull();
    }

    // Orchard Fields uses "percentage": plot 1 costs 310 000, so the minimum is 15 500.
    [Test]
    public async Task Development_with_percentage_deposit_uses_percentage_strategy(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        const string orchardPlot1 = "/v1/units/0199a4f0-0000-7000-8001-000000000004/reservations";

        using var low = await client.PostAsJsonAsync(orchardPlot1, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, cancellationToken);
        using var enough = await client.PostAsJsonAsync(orchardPlot1, new { buyerId = Guid.CreateVersion7(), deposit = 15_500m, currency = "GBP" }, cancellationToken);

        await Assert.That(low.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        var problem = JsonElement.Parse(await low.Content.ReadAsStringAsync(cancellationToken));
        await Assert.That(problem.GetProperty("minimum").GetDecimal()).IsEqualTo(15_500m);
        await Assert.That(enough.StatusCode).IsEqualTo(HttpStatusCode.Created);
    }
}
