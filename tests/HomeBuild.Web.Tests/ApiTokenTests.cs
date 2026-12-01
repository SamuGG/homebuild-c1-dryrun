using System.Net;
using HomeBuild.Web.Auth;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Web.Tests;

/// <summary>
/// C5 Lab 5 regression: a form post reaches the API with the signed-in user's access token, through the real
/// ReservationsClient, UserApi, AccessTokenHandler and TokenStore (only the API's HTTP endpoint is faked).
/// </summary>
public sealed class ApiTokenTests
{
    private sealed class FakeApi : HttpMessageHandler
    {
        public string? Authorization;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent($$"""{"id":"{{Guid.NewGuid()}}"}"""),
            });
        }
    }

    [Test]
    public async Task Reservation_post_sends_the_users_access_token_to_the_api(CancellationToken cancellationToken)
    {
        var api = new FakeApi();
        await using var web = new WebFactory(new FakeCatalogue());
        await using var withApi = web.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddHttpClient("api").ConfigurePrimaryHttpMessageHandler(() => api)));
        var store = withApi.Services.GetRequiredService<TokenStore>();
        await store.SetAsync("test-session", new SessionTokens("test-access", "test-refresh", DateTimeOffset.UtcNow.AddHours(1)), cancellationToken);
        using var client = withApi.CreateClient(new() { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Test-Role", "buyer");

        var page = await client.GetStringAsync($"/units/{FakeCatalogue.Plot1}", cancellationToken);
        var token = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value);
        using var response = await client.PostAsync($"/units/{FakeCatalogue.Plot1}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "reserve", ["Model.Deposit"] = "20000", ["Model.AcceptTerms"] = "true", ["__RequestVerificationToken"] = token,
        }), cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That(api.Authorization).IsEqualTo("Bearer test-access");
    }
}
