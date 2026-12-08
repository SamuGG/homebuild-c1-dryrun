using HomeBuild.Testing;

using Microsoft.Playwright;

using TUnit.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>C6 Lab 5: the buyer and staff journeys, from the storage state scripts/e2e-users.sh saved.</summary>
[OptIn(E2E.OptInVariable, E2E.OptInReason)]
public sealed class SignedInJourneys : BrowserTest
{
    private async Task<IPage> SignedInPageAsync(string role)
    {
        var state = SignIn.StatePath(role);
        Skip.Unless(File.Exists(state), $"No saved sign-in for {role}: run scripts/e2e-users.sh.");
        var context = await Browser.NewContextAsync(new() { StorageStatePath = state });
        return await context.NewPageAsync();
    }

    [Test]
    public async Task Buyer_reserves_a_unit_and_sees_it_in_My_Home()
    {
        await JourneyData.ResetAsync();
        var page = await SignedInPageAsync("buyer");
        await page.GotoAsync($"{E2E.WebUrl}/units/{JourneyData.JourneyUnit}");
        await Keyboard.AssertEverythingReachableWithVisibleFocusAsync(page);

        await page.GetByLabel("Deposit (GBP)").FillAsync("2000");
        await page.GetByLabel("I accept the reservation terms").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Reserve" }).ClickAsync();

        await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/my-home\\?reservation="));
        var reservation = new Uri(page.Url).Query.Split('=')[1];
        await Assertions.Expect(page.GetByTestId($"reservation-{reservation}")).ToBeVisibleAsync();
        await Keyboard.AssertEverythingReachableWithVisibleFocusAsync(page);
    }

    [Test]
    public async Task Staff_filters_the_milestone_board()
    {
        var page = await SignedInPageAsync("site-manager");
        await page.GotoAsync($"{E2E.WebUrl}/staff/developments/0199a4f0-0000-7000-8000-000000000001/board");
        // Wait for the island to be interactive (never a fixed delay): before that, a change wouldn't reach the circuit.
        await Assertions.Expect(page.GetByTestId("board")).ToHaveAttributeAsync("data-interactive", "true");
        await Keyboard.AssertEverythingReachableWithVisibleFocusAsync(page);

        var all = await page.GetByTestId("board-row").CountAsync();
        var stage = (await page.Locator("#stage option").AllInnerTextsAsync()).Skip(1).First();
        await page.Locator("#stage").SelectOptionAsync(new SelectOptionValue { Label = stage });

        await Assertions.Expect(page.GetByTestId("board-row")).Not.ToHaveCountAsync(all);
        foreach (var row in await page.GetByTestId("board-row").AllAsync())
        {
            await Assertions.Expect(row).ToContainTextAsync("● now");
        }
    }

    [Test]
    public async Task Escape_closes_the_gallery_dialog()
    {
        var page = await Browser.NewPageAsync();
        await page.GotoAsync($"{E2E.WebUrl}/dev/components");
        await Assertions.Expect(page.GetByTestId("gallery")).ToHaveAttributeAsync("data-interactive", "true");

        await page.GetByRole(AriaRole.Button, new() { Name = "Open dialog" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assert.That(await page.EvaluateAsync<bool>("() => document.querySelector('dialog').contains(document.activeElement)")).IsTrue().Because("Tab left the open dialog.");
        await page.Keyboard.PressAsync("Escape");

        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("dialog-state")).ToHaveTextAsync("closed");
    }
}