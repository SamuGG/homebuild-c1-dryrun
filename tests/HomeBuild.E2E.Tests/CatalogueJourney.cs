using HomeBuild.Testing;

using Microsoft.Playwright;

using TUnit.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>C6 Lab 5: the anonymous journey: catalogue → development → unit → its price.</summary>
[OptIn(E2E.OptInVariable, E2E.OptInReason)]
public sealed class CatalogueJourney : PageTest
{
    [Test]
    public async Task Visitor_browses_to_a_unit_and_sees_its_price()
    {
        var page = Page;
        await page.GotoAsync($"{E2E.WebUrl}/developments");
        await Keyboard.AssertEverythingReachableWithVisibleFocusAsync(page);

        await page.GetByRole(AriaRole.Link, new() { Name = "Riverside Gardens" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Riverside Gardens" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Plot 1", Exact = true }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Plot 1" })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("dd data")).ToHaveTextAsync("£250,000");
        await Keyboard.AssertEverythingReachableWithVisibleFocusAsync(page);
    }
}