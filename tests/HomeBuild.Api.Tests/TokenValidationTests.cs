using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C4 Lab 3 acceptance tests: the API accepts only valid Cognito access tokens for its own clients.</summary>
public sealed class TokenValidationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed record Me(string? Subject, string? ClientId, List<string> Roles);

    private static async Task<HttpResponseMessage> MeAsync(ApiFactory api, string? token)
    {
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/me", TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Expired_token_returns_401()
    {
        await using var api = await postgres.NewApiAsync();
        using var response = await MeAsync(api, TestTokens.Access("buyer", expires: DateTime.UtcNow.AddMinutes(-10)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Token_from_other_client_returns_401()
    {
        await using var api = await postgres.NewApiAsync();
        using var response = await MeAsync(api, TestTokens.Access("buyer", clientId: TestTokens.OtherClientId));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Id_token_used_as_access_token_returns_401()
    {
        await using var api = await postgres.NewApiAsync();
        using var response = await MeAsync(api, TestTokens.Id("buyer"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Buyer_token_has_buyer_role()
    {
        await using var api = await postgres.NewApiAsync();
        var sub = Guid.NewGuid().ToString();
        using var response = await MeAsync(api, TestTokens.Access("buyer", sub));
        var me = await response.Content.ReadFromJsonAsync<Me>(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((sub, TestTokens.ClientId), (me!.Subject, me.ClientId));
        Assert.Equal(["buyer"], me.Roles);
    }

    [Fact]
    public async Task Catalogue_reads_are_anonymous()
    {
        await using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        string[] reads = ["/v1/developments", "/v1/developments/0199a4f0-0000-7000-8000-000000000001", "/v1/developments/0199a4f0-0000-7000-8000-000000000001/units",
            "/v1/units/0199a4f0-0000-7000-8001-000000000001", "/v1/units/search?q=oak", "/v2/developments/0199a4f0-0000-7000-8000-000000000001/units"];
        foreach (var read in reads)
        {
            using var response = await client.GetAsync(read, TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{read}: {(int)response.StatusCode}");
        }

        // The development page mixes in Sales data, and reservations are private: both need a user.
        using var page = await client.GetAsync("/v1/developments/0199a4f0-0000-7000-8000-000000000001/page", TestContext.Current.CancellationToken);
        using var reserve = await client.PostAsJsonAsync("/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations", new { buyerId = Guid.NewGuid(), deposit = 1000m, currency = "GBP" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, page.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, reserve.StatusCode);
    }
}
