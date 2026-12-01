using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C4 Lab 3 acceptance tests: the API accepts only valid Cognito access tokens for its own clients.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class TokenValidationTests(PostgresFixture postgres)
{
    private sealed record Me(string? Subject, string? ClientId, List<string> Roles);

    private static async Task<HttpResponseMessage> MeAsync(ApiFactory api, string? token)
    {
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/me", TestContext.Current!.Execution.CancellationToken);
    }

    [Test]
    public async Task Expired_token_returns_401()
    {
        await using var api = await postgres.NewApiAsync();
        using var response = await MeAsync(api, TestTokens.Access("buyer", expires: DateTime.UtcNow.AddMinutes(-10)));

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await Assert.That(response.Content.Headers.ContentType?.MediaType).IsEqualTo("application/problem+json");
    }

    [Test]
    public async Task Token_from_other_client_returns_401()
    {
        await using var api = await postgres.NewApiAsync();
        using var response = await MeAsync(api, TestTokens.Access("buyer", clientId: TestTokens.OtherClientId));

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task Id_token_used_as_access_token_returns_401()
    {
        await using var api = await postgres.NewApiAsync();
        using var response = await MeAsync(api, TestTokens.Id("buyer"));

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task Buyer_token_has_buyer_role(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        var sub = Guid.NewGuid().ToString();
        using var response = await MeAsync(api, TestTokens.Access("buyer", sub));
        var me = await response.Content.ReadFromJsonAsync<Me>(cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That((me!.Subject, me.ClientId)).IsEqualTo((sub, TestTokens.ClientId));
        await Assert.That(me.Roles).IsEquivalentTo(["buyer"]);
    }

    [Test]
    public async Task Catalogue_reads_are_anonymous(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        string[] reads = ["/v1/developments", "/v1/developments/0199a4f0-0000-7000-8000-000000000001", "/v1/developments/0199a4f0-0000-7000-8000-000000000001/units",
            "/v1/units/0199a4f0-0000-7000-8001-000000000001", "/v1/units/search?q=oak", "/v2/developments/0199a4f0-0000-7000-8000-000000000001/units"];
        foreach (var read in reads)
        {
            using var response = await client.GetAsync(read, cancellationToken);
            await Assert.That(response.StatusCode == HttpStatusCode.OK).IsTrue().Because($"{read}: {(int)response.StatusCode}");
        }

        // The development page mixes in Sales data, and reservations are private: both need a user.
        using var page = await client.GetAsync("/v1/developments/0199a4f0-0000-7000-8000-000000000001/page", cancellationToken);
        using var reserve = await client.PostAsJsonAsync("/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations", new { buyerId = Guid.NewGuid(), deposit = 1000m, currency = "GBP" }, cancellationToken);
        await Assert.That(page.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await Assert.That(reserve.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }
}
