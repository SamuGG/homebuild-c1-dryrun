using System.Net;
using System.Net.Http.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 4: only the site manager assigned to a development works on its milestones and diary.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class SiteAccessTests(PostgresFixture postgres)
{
    /// <summary>Seeded: site manager A runs Riverside Gardens (plots 1–3), B runs Orchard Fields (plots 4–6).</summary>
    public const string SiteManagerB = TestTokens.SiteManagerB;
    public const string OrchardFields = "0199a4f0-0000-7000-8000-000000000002";
    public const string RiversidePlot1 = "0199a4f0-0000-7000-8001-000000000001";

    [Test]
    [AsStaff("site-manager", Sub = SiteManagerB)]
    public async Task Site_manager_from_another_development_gets_403(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v2/units/{RiversidePlot1}/milestones/Foundations/complete", new { }, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    [Test]
    [AsStaff("site-manager", Sub = SiteManagerB)]
    public async Task Development_named_in_the_body_is_ignored(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();

        // B is assigned to Orchard Fields and names it, for a Riverside unit.
        using var response = await client.PostAsJsonAsync($"/v2/units/{RiversidePlot1}/milestones/Foundations/complete",
            new { developmentId = OrchardFields }, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }
}
