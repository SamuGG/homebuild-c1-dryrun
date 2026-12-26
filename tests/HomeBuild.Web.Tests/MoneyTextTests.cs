using HomeBuild.Testing;
using HomeBuild.Web.Components.Ui;

namespace HomeBuild.Web.Tests;

/// <summary>Amounts read the same whatever the machine's settings (the cases are shared by the API and the web app).</summary>
public sealed class MoneyTextTests
{
    [Test]
    [MethodDataSource(typeof(MoneyCases), nameof(MoneyCases.InEachCulture))]
    public async Task Amount_is_written_for_the_UK(string culture, decimal amount, string currency, string text)
    {
        await Assert.That(MoneyCases.In(culture, () => MoneyText.Of(amount, currency))).IsEqualTo(text);
    }
}