using HomeBuild.Domain;

namespace HomeBuild.Payments.Tests;

/// <summary>C8 Lab 1: boundary rows (C6) for the one conversion from Money to minor units.</summary>
public sealed class MinorUnitsTests
{
    public static IEnumerable<Func<(decimal Amount, string Currency, long? Expected)>> Rows()
    {
        yield return () => (1_000m, "GBP", 100_000);
        yield return () => (1_234.56m, "GBP", 123_456);
        yield return () => (0.01m, "EUR", 1);
        yield return () => (0m, "GBP", 0);
        yield return () => (5_000m, "JPY", 5_000);
        yield return () => (10.005m, "GBP", null);   // half a penny: refused, never rounded
        yield return () => (5_000.5m, "JPY", null);  // yen have no minor unit
    }

    [Test]
    [MethodDataSource(nameof(Rows))]
    public async Task Converts_or_refuses(decimal amount, string currency, long? expected) =>
        await Assert.That(MinorUnits.From(new Money(amount, currency))).IsEqualTo(expected);
}
