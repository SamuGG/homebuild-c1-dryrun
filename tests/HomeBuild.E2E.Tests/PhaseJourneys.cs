using System.Globalization;
using System.Text.RegularExpressions;

using HomeBuild.Testing;

using Microsoft.Playwright;

using TUnit.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>
/// C10 Lab 6: Phases 3 and 4 end to end, against the running system (API, web app, worker host, real SQS, SNS and S3). Each
/// journey sets up its own data on its own unit and waits for states (reloading the static page until it shows one), never for a
/// fixed time. Payment stops at Stripe's hosted page; a signed test webhook stands in for the card.
/// </summary>
[OptIn(E2E.OptInVariable, E2E.OptInReason)]
public sealed partial class PhaseJourneys : BrowserTest
{
    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(60);

    // A 1×1 PNG: a real image, so the timeline's <img> loads it from S3.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private async Task<IPage> SignedInPageAsync(string role)
    {
        var state = SignIn.StatePath(role);
        Skip.Unless(File.Exists(state), $"No saved sign-in for {role}: run scripts/e2e-users.sh.");
        var context = await Browser.NewContextAsync(new() { StorageStatePath = state });
        return await context.NewPageAsync();
    }

    /// <summary>Reloads the page until the locator shows: the page is static SSR, so a later state needs a new request.</summary>
    private static async Task ReloadUntilVisibleAsync(IPage page, ILocator locator)
    {
        var deadline = DateTimeOffset.UtcNow + StateTimeout;
        while (true)
        {
            try
            {
                await Assertions.Expect(locator).ToBeVisibleAsync(new() { Timeout = 2_000 });
                return;
            }
            catch (PlaywrightException) when (DateTimeOffset.UtcNow < deadline)
            {
                await page.ReloadAsync();
            }
        }
    }

    /// <summary>Buyer A reserves the unit in the web app; the deposit's Checkout webhook confirms it. Returns the reservation ID.</summary>
    private static async Task<string> ConfirmedReservationAsync(IPage buyer, Guid unit)
    {
        await buyer.GotoAsync($"{E2E.WebUrl}/units/{unit}");
        await buyer.GetByLabel("Deposit (GBP)").FillAsync("2000");
        await buyer.GetByLabel("I accept the reservation terms").CheckAsync();
        await buyer.GetByRole(AriaRole.Button, new() { Name = "Reserve" }).ClickAsync();
        await buyer.WaitForURLAsync(new Regex("/my-home\\?reservation="));
        var reservation = new Uri(buyer.Url).Query.Split('=')[1];

        await PhaseJourneyData.DeliverPaidWebhookAsync($"cs_e2e_{Guid.NewGuid():N}", 200_000,
            new Dictionary<string, string> { ["tenant_id"] = PhaseJourneyData.Tenant.ToString(), ["reservation_id"] = reservation }, reservation);
        await ReloadUntilVisibleAsync(buyer, buyer.GetByTestId($"reservation-{reservation}").GetByText("Confirmed"));
        return reservation;
    }

    [Test]
    public async Task Extras_from_milestone_to_paid()
    {
        var unit = PhaseJourneyData.ExtrasUnit;
        await PhaseJourneyData.ResetAsync(unit);
        var buyer = await SignedInPageAsync("buyer");
        var reservation = await ConfirmedReservationAsync(buyer, unit);

        // The site manager completes the frame through the API: MilestoneCompleted → SNS → the extras queue → the read model.
        await PhaseJourneyData.CompleteMilestoneAsync(unit, "Frame");
        var extras = buyer.GetByTestId($"extras-{reservation}");
        await ReloadUntilVisibleAsync(buyer, extras.GetByText("Kitchen upgrade: premium"));

        await extras.Locator("li", new() { HasText = "Kitchen upgrade: premium" }).GetByRole(AriaRole.Button, new() { Name = "Add" }).ClickAsync();
        var basket = buyer.GetByTestId($"basket-{reservation}");
        await Assertions.Expect(basket.GetByRole(AriaRole.Button, new() { Name = "Pay for extras" })).ToBeVisibleAsync();
        await basket.GetByRole(AriaRole.Button, new() { Name = "Pay for extras" }).ClickAsync();

        // Stripe's hosted page (a cross-origin card frame and hCaptcha): the journey stops here.
        await buyer.WaitForURLAsync(new Regex("^https://checkout\\.stripe\\.com/"), new() { Timeout = 30_000 });
        await buyer.GotoAsync($"{E2E.WebUrl}/my-home?reservation={reservation}");
        await Assertions.Expect(basket.GetByText("Confirming", new() { Exact = true })).ToBeVisibleAsync();

        var row = await PhaseJourneyData.ScalarAsync(
            "SELECT b.id || ' ' || b.session_id || ' ' || (SELECT sum(i.unit_price * i.quantity) * 100 FROM extras.basket_items i WHERE i.basket_id = b.id)::bigint FROM extras.baskets b WHERE b.reservation_id = @r",
            ("r", Guid.Parse(reservation)));
        var parts = row!.Split(' ');
        await PhaseJourneyData.DeliverPaidWebhookAsync(parts[1], long.Parse(parts[2], CultureInfo.InvariantCulture), new Dictionary<string, string>
        {
            ["kind"] = "extras",
            ["tenant_id"] = PhaseJourneyData.Tenant.ToString(),
            ["basket_id"] = parts[0],
            ["reservation_id"] = reservation,
        }, parts[0]);

        await ReloadUntilVisibleAsync(buyer, basket.GetByText("Paid", new() { Exact = true }));
    }

    [Test]
    public async Task Snag_from_handover_to_confirmed()
    {
        var unit = PhaseJourneyData.SnagUnit;
        await PhaseJourneyData.ResetAsync(unit);
        var buyer = await SignedInPageAsync("buyer");
        var reservation = await ConfirmedReservationAsync(buyer, unit);
        // Buyer A's My Home may show other homes' aftercare: this journey's report form is the one for its reservation.
        var report = buyer.Locator($"form:has(input[name='_handler'][value='report-snag-{Guid.Parse(reservation):N}'])");

        // Handover, by the site manager.
        var staff = await SignedInPageAsync("site-manager");
        await staff.GotoAsync($"{E2E.WebUrl}/staff/units/{unit}/handover");
        foreach (var item in new[] { "Keys", "Meter readings", "Warranty documents" })
        {
            await staff.GetByLabel(item, new() { Exact = true }).CheckAsync();
        }

        await staff.GetByLabel("Warranty documents (one per line)").FillAsync("NHBC Buildmark\nBoiler warranty");
        await staff.GetByRole(AriaRole.Button, new() { Name = "Complete handover" }).ClickAsync();
        await Assertions.Expect(staff.GetByRole(AriaRole.Status)).ToContainTextAsync("Handover complete");

        // The buyer reports a snag and adds a photo (straight to S3 with the pre-signed POST).
        var area = $"Kitchen {Guid.NewGuid():N}"[..16];
        await buyer.GotoAsync($"{E2E.WebUrl}/my-home");
        await report.GetByLabel("Area").FillAsync(area);
        await report.GetByLabel("Description").FillAsync("Cupboard door won't close");
        await report.GetByRole(AriaRole.Button, new() { Name = "Report snag" }).ClickAsync();
        var card = buyer.Locator("li[data-testid^='snag-']", new() { HasText = area });
        await Assertions.Expect(card.Locator("p").First).ToContainTextAsync("Reported");
        await card.Locator("input[type=file]").SetInputFilesAsync(new FilePayload { Name = "door.png", MimeType = "image/png", Buffer = Png });
        await card.GetByRole(AriaRole.Button, new() { Name = "Upload" }).ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Img, new() { Name = "Snag photo" })).ToBeVisibleAsync();
        await Assert.That(await card.GetByRole(AriaRole.Img, new() { Name = "Snag photo" }).EvaluateAsync<int>("img => img.naturalWidth")).IsEqualTo(1);

        // Site manager: acknowledge, schedule, fix. Buyer: dispute. Site manager: schedule, fix. Buyer: confirm.
        var visit = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await ActAsync(staff, $"{E2E.WebUrl}/staff/developments/{PhaseJourneyData.Development}/snags", area, "Acknowledge", "Acknowledged");
        await ActAsync(staff, $"{E2E.WebUrl}/staff/developments/{PhaseJourneyData.Development}/snags", area, "Schedule", "Scheduled", visit);
        await ActAsync(staff, $"{E2E.WebUrl}/staff/developments/{PhaseJourneyData.Development}/snags", area, "Fix", "Fixed");
        await ActAsync(buyer, $"{E2E.WebUrl}/my-home", area, "Dispute", "Disputed");
        await ActAsync(staff, $"{E2E.WebUrl}/staff/developments/{PhaseJourneyData.Development}/snags", area, "Schedule", "Scheduled", visit);
        await ActAsync(staff, $"{E2E.WebUrl}/staff/developments/{PhaseJourneyData.Development}/snags", area, "Fix", "Fixed");
        await ActAsync(buyer, $"{E2E.WebUrl}/my-home", area, "Confirm", "Confirmed");

        // The defects cut-off: the rules' clock moves past the end of the period (Debug build, /dev/clock).
        try
        {
            await PhaseJourneyData.AdvanceRulesClockAsync(800);
            await buyer.GotoAsync($"{E2E.WebUrl}/my-home");
            await report.GetByLabel("Area").FillAsync("Hallway");
            await report.GetByLabel("Description").FillAsync("Skirting board loose");
            await report.GetByRole(AriaRole.Button, new() { Name = "Report snag" }).ClickAsync();
            await Assertions.Expect(report.GetByRole(AriaRole.Alert)).ToContainTextAsync("maintenance request");
        }
        finally
        {
            await PhaseJourneyData.AdvanceRulesClockAsync(0);
        }
    }

    /// <summary>On the page, press the snag's action and wait until the snag shows its new state.</summary>
    private static async Task ActAsync(IPage page, string url, string area, string action, string expectedState, string? visitOn = null)
    {
        await page.GotoAsync(url);
        var card = page.Locator("li[data-testid^='snag-']", new() { HasText = area });
        if (visitOn is not null)
        {
            await card.Locator("input[name=VisitOn]").FillAsync(visitOn);
        }

        await card.GetByRole(AriaRole.Button, new() { Name = action, Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("li[data-testid^='snag-']", new() { HasText = area }).Locator("p").First).ToContainTextAsync(expectedState);
    }
}