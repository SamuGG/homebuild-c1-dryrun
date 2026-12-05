using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

namespace HomeBuild.Domain.Tests.Construction;

/// <summary>C7 Lab 3: stage payment schedules.</summary>
public sealed class StagePaymentScheduleTests
{
    private static readonly (Milestone, decimal)[] TenTwentyThirtyForty =
        [(Milestone.Foundations, 10m), (Milestone.Frame, 20m), (Milestone.Roof, 30m), (Milestone.PracticalCompletion, 40m)];

    private static readonly (Milestone, decimal)[] Thirds =
        [(Milestone.Foundations, 33.33m), (Milestone.Roof, 33.33m), (Milestone.PracticalCompletion, 33.34m)];

    public static IEnumerable<TestDataRow<(decimal Price, string Schedule, string Expected)>> Prices()
    {
        yield return new((249_999.99m, "10/20/30/40", "24999.99 49999.99 74999.99 100000.02"), DisplayName: "£249,999.99 at 10/20/30/40");
        yield return new((250_000m, "10/20/30/40", "25000 50000 75000 100000"), DisplayName: "£250,000 at 10/20/30/40");
        yield return new((100m, "thirds", "33.33 33.33 33.34"), DisplayName: "£100 in thirds");
        yield return new((0.01m, "thirds", "0 0 0.01"), DisplayName: "one penny in thirds");
        yield return new((199_999.97m, "thirds", "66659.99 66659.99 66679.99"), DisplayName: "£199,999.97 in thirds");
    }

    [Test]
    [MethodDataSource(nameof(Prices))]
    public async Task Percentage_schedule_sums_to_the_price_including_the_rounding_penny(decimal price, string schedule, string expected)
    {
        var payments = new PercentageOfPrice(schedule == "thirds" ? Thirds : TenTwentyThirtyForty).PaymentsFor(new Money(price, "GBP"));

        await Assert.That(payments.Select(p => p.Amount.Amount)).IsEquivalentTo(expected.Split(' ').Select(e => decimal.Parse(e, System.Globalization.CultureInfo.InvariantCulture)));
        await Assert.That(payments.Sum(p => p.Amount.Amount)).IsEqualTo(price);
    }
}
