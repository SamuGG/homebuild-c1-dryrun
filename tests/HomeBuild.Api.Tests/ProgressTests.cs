using System.Net.Http.Json;
using System.Text.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C5 Lab 6: the buyer's progress is a buyer DTO; staff fields never leave the API for a buyer.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ProgressTests(PostgresFixture postgres)
{
    [Test]
    [AsBuyer(Tenant = "A")]
    public async Task Buyer_progress_response_has_no_internal_fields(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        using var buyer = api.CreateClient();
        using var created = await buyer.PostAsJsonAsync("/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations",
            new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        created.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(await buyer.GetStringAsync("/v2/me/progress", cancellationToken));
        var home = (await Assert.That(json.RootElement.EnumerateArray()).HasSingleItem());
        var names = home.EnumerateObject().Select(p => p.Name).ToHashSet();

        await Assert.That(names).IsEquivalentTo(["reservationId", "plotNumber", "reservationState", "holdExpiresAt", "progress", "percentComplete", "documents", "paymentNotice"]);
        string[] internalFields = ["siteNotes", "signedOffBy", "stageIndex", "stage", "salesStatus", "unitId", "buyerId", "tenantId"];
        await Assert.That(names).DoesNotContain(internalFields.Contains);
        await Assert.That(home.ToString()).DoesNotContain("Inspection passed");
    }
}
