using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 3: a development's StageSchedule key resolves a keyed schedule.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class StagePaymentScheduleRegistrationTests(PostgresFixture postgres)
{
    [Test]
    [Arguments("percentage", "25000 50000 75000 100000")]
    [Arguments("fixed", "10000 20000 220000")]
    public async Task Schedule_key_resolves_a_keyed_schedule(string key, string expected)
    {
        using var api = await postgres.NewApiAsync();

        var schedule = api.Services.GetRequiredKeyedService<IStagePaymentSchedule>(key);
        var payments = schedule.PaymentsFor(new Money(250_000m, "GBP"));

        await Assert.That(string.Join(' ', payments.Select(p => p.Amount.Amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)))).IsEqualTo(expected);
    }
}