using System.ComponentModel.DataAnnotations;
using System.Reflection;

using HomeBuild.Web.Components.Forms;
using HomeBuild.Web.Components.Pages.Staff;

namespace HomeBuild.Web.Tests;

/// <summary>The limits on what the forms accept.</summary>
public sealed class FormLimitTests
{
    // With a type and text limits, RangeAttribute converts them on first use without a lock: two first submits at once can
    // throw InvalidCastException and answer 500.
    [Test]
    public async Task Form_models_never_give_range_limits_as_text()
    {
        var ranges = typeof(ReserveForm).Assembly.GetTypes()
            .SelectMany(t => t.GetProperties().Select(p => (Name: $"{t.Name}.{p.Name}", Range: p.GetCustomAttribute<RangeAttribute>())))
            .Where(r => r.Range is not null)
            .ToList();

        await Assert.That(ranges).IsNotEmpty();
        await Assert.That(ranges.Where(r => r.Range!.Minimum is string).Select(r => r.Name)).IsEmpty();
    }

    public static IEnumerable<TestDataRow<(object Model, string Field, bool Valid)>> Boundaries()
    {
        (Func<decimal, object> Model, string Field, decimal Maximum)[] amounts =
        [
            (v => new ReserveForm.ReserveModel { Deposit = v, AcceptTerms = true }, nameof(ReserveForm.ReserveModel.Deposit), 1_000_000m),
            (v => new EditUnit.EditUnitModel { Price = v, Description = "Corner plot." }, nameof(EditUnit.EditUnitModel.Price), 100_000_000m),
        ];
        foreach (var (model, field, maximum) in amounts)
        {
            yield return new((model(0.6m), field, false), DisplayName: $"{field}: rounds up to the minimum");
            yield return new((model(0.99m), field, false), DisplayName: $"{field}: minimum minus one penny");
            yield return new((model(1m), field, true), DisplayName: $"{field}: minimum");
            yield return new((model(1.01m), field, true), DisplayName: $"{field}: minimum plus one penny");
            yield return new((model(maximum - 0.01m), field, true), DisplayName: $"{field}: maximum minus one penny");
            yield return new((model(maximum), field, true), DisplayName: $"{field}: maximum");
            yield return new((model(maximum + 0.01m), field, false), DisplayName: $"{field}: maximum plus one penny");
        }

        yield return new((new ReserveForm.ReserveModel { Deposit = 1m, AcceptTerms = false }, nameof(ReserveForm.ReserveModel.AcceptTerms), false), DisplayName: "AcceptTerms: not accepted");
        yield return new((new ReserveForm.ReserveModel { Deposit = 1m, AcceptTerms = true }, nameof(ReserveForm.ReserveModel.AcceptTerms), true), DisplayName: "AcceptTerms: accepted");
    }

    [Test]
    [MethodDataSource(nameof(Boundaries))]
    public async Task Field_is_accepted_only_within_its_limits(object model, string field, bool valid)
    {
        var errors = new List<ValidationResult>();
        await Validator.TryValidateObjectAsync(model, new ValidationContext(model), errors, validateAllProperties: true);

        await Assert.That(errors.SelectMany(e => e.MemberNames)).IsEquivalentTo(valid ? [] : new[] { field });
    }
}