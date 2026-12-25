using System.ComponentModel.DataAnnotations;
using System.Reflection;

using HomeBuild.Api.Modules.Catalogue.EditUnit;
using HomeBuild.Api.Modules.Sales.ReserveUnit;

namespace HomeBuild.Api.Tests;

/// <summary>The limits on amounts in request bodies.</summary>
public sealed class RequestRangeTests
{
    // With a type and text limits, RangeAttribute converts them on first use without a lock: two first requests at once can
    // throw InvalidCastException and answer 500.
    [Test]
    public async Task Request_records_never_give_range_limits_as_text()
    {
        var ranges = typeof(Program).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal))
            .SelectMany(t => t.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => (Name: $"{t.Name}.{p.Name}", Range: p.GetCustomAttribute<RangeAttribute>()))
                .Concat(t.GetProperties().Select(p => (Name: $"{t.Name}.{p.Name}", Range: p.GetCustomAttribute<RangeAttribute>()))))
            .Where(r => r.Range is not null)
            .ToList();

        await Assert.That(ranges).IsNotEmpty();
        await Assert.That(ranges.Where(r => r.Range!.Minimum is string).Select(r => r.Name)).IsEmpty();
    }

    public static IEnumerable<TestDataRow<(Type Request, string Amount, decimal Value, bool Valid)>> Boundaries()
    {
        (Type, string, decimal, decimal)[] limits =
        [
            (typeof(ReserveRequest), nameof(ReserveRequest.Deposit), 0.01m, 1_000_000m),
            (typeof(EditUnitRequest), nameof(EditUnitRequest.Price), 1m, 100_000_000m),
        ];
        foreach (var (request, amount, minimum, maximum) in limits)
        {
            yield return new((request, amount, minimum - 0.01m, false), DisplayName: $"{amount}: minimum minus one penny");
            yield return new((request, amount, minimum, true), DisplayName: $"{amount}: minimum");
            yield return new((request, amount, minimum + 0.01m, true), DisplayName: $"{amount}: minimum plus one penny");
            yield return new((request, amount, maximum - 0.01m, true), DisplayName: $"{amount}: maximum minus one penny");
            yield return new((request, amount, maximum, true), DisplayName: $"{amount}: maximum");
            yield return new((request, amount, maximum + 0.01m, false), DisplayName: $"{amount}: maximum plus one penny");
        }

        // Whole-number limits would pick RangeAttribute's int constructor, which rounds the amount first: 0.6 would pass as 1.
        yield return new((typeof(EditUnitRequest), nameof(EditUnitRequest.Price), 0.6m, false), DisplayName: "Price: rounds up to the minimum");
    }

    [Test]
    [MethodDataSource(nameof(Boundaries))]
    public async Task Amount_is_accepted_only_within_its_limits(Type request, string amount, decimal value, bool valid)
    {
        var range = request.GetConstructors().Single().GetParameters().Single(p => p.Name == amount).GetCustomAttribute<RangeAttribute>()!;

        await Assert.That(range.IsValid(value)).IsEqualTo(valid);
    }
}