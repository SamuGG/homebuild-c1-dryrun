using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C5 Lab 6: the buyer's progress is a buyer DTO; staff fields never leave the API for a buyer.</summary>
public sealed class ProgressTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Buyer_progress_response_has_no_internal_fields()
    {
        await using var api = await postgres.NewApiAsync();
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer"));
        using var created = await buyer.PostAsJsonAsync("/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations",
            new { deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);
        created.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(await buyer.GetStringAsync("/v2/me/progress", TestContext.Current.CancellationToken));
        var home = Assert.Single(json.RootElement.EnumerateArray());
        var names = home.EnumerateObject().Select(p => p.Name).ToHashSet();

        Assert.Equal(["reservationId", "plotNumber", "reservationState", "holdExpiresAt", "progress", "percentComplete", "documents"], names);
        string[] internalFields = ["siteNotes", "signedOffBy", "stageIndex", "stage", "salesStatus", "unitId", "buyerId", "tenantId"];
        Assert.DoesNotContain(names, internalFields.Contains);
        Assert.DoesNotContain("Inspection passed", home.ToString(), StringComparison.Ordinal);
    }
}
