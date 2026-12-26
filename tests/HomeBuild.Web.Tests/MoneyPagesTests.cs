using System.Net;
using System.Text.RegularExpressions;

using HomeBuild.Web.Api;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Web.Tests;

/// <summary>Every page that shows an amount writes it the same way, pence included.</summary>
public sealed partial class MoneyPagesTests
{
    private static readonly Guid Home = Guid.Parse("0199a4f0-0000-7000-8005-000000000001");

    private sealed class FakeProgress : IProgressClient
    {
        public Task<BoardView?> GetBoardAsync(Guid developmentId, string show, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<BuyerHome>> GetMyProgressAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuyerHome>>([new(Home, 1, "Held", DateTimeOffset.UnixEpoch, "The roof is on", 40, [])]);

        public Task<IReadOnlyList<BuyerNotification>> GetMyNotificationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuyerNotification>>([]);

        public Task<IReadOnlyList<OpenExtra>> GetOpenExtrasAsync(Guid reservationId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OpenExtra>>([new(Guid.NewGuid(), "Oak floor", "Flooring", 1_250.50m, "GBP", "Plastering")]);

        public Task<IReadOnlyList<ExtraWindow>> GetExtrasAsync(Guid developmentId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ExtraWindow>>([new(Guid.NewGuid(), "Oak floor", "Flooring", 1_250.50m, "GBP", "Roof", "Plastering", null, 1)]);
    }

    private sealed class FakeExtras : IExtrasClient
    {
        public Task<BasketView?> GetBasketAsync(Guid reservationId, CancellationToken cancellationToken) =>
            Task.FromResult<BasketView?>(new(Guid.NewGuid(), "Open", "GBP", [new(Guid.NewGuid(), "Extra socket", 3, 49.95m)], 149.85m, null, null));

        public Task<ApiProblem?> AddAsync(Guid reservationId, Guid extraId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApiProblem?> RemoveAsync(Guid reservationId, Guid extraId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<(Uri? Url, ApiProblem? Problem)> CheckoutAsync(Guid reservationId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryField();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    private static WebApplicationFactory<Program> WithExtras(WebFactory web) => web.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
    {
        s.AddSingleton<IProgressClient, FakeProgress>();
        s.AddSingleton<IExtrasClient, FakeExtras>();
    }));

    private static HttpClient SignedIn(WebApplicationFactory<Program> web, string role)
    {
        var client = web.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Test-Role", role);
        return client;
    }

    /// <summary>The page as a person reads it: no tags, entities decoded.</summary>
    private static string TextOf(string html) => WebUtility.HtmlDecode(Tags().Replace(html, ""));

    [Test]
    public async Task Basket_shows_prices_line_totals_and_the_total_with_pence(CancellationToken cancellationToken)
    {
        await using var web = new WebFactory(new FakeCatalogue());
        await using var withExtras = WithExtras(web);
        using var client = SignedIn(withExtras, "buyer");

        var page = TextOf(await client.GetStringAsync("/my-home", cancellationToken));

        await Assert.That(page).Contains("(Flooring, £1,250.50, closes at Plastering)");
        await Assert.That(page).Contains("Extra socket × 3 £149.85");
        await Assert.That(page).Contains("Total £149.85");
    }

    [Test]
    public async Task Staff_list_of_extras_shows_prices_with_pence(CancellationToken cancellationToken)
    {
        await using var web = new WebFactory(new FakeCatalogue());
        await using var withExtras = WithExtras(web);
        using var client = SignedIn(withExtras, "site-manager");

        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/staff/developments/{FakeCatalogue.Riverside}/extras", cancellationToken));

        await Assert.That(page).Contains("<td>£1,250.50</td>");
    }

    [Test]
    public async Task Price_out_of_range_names_the_limits_in_pounds(CancellationToken cancellationToken)
    {
        await using var web = new WebFactory(new FakeCatalogue());
        using var client = SignedIn(web, "admin");
        var form = await client.GetStringAsync($"/staff/units/{FakeCatalogue.Plot1}/edit", cancellationToken);
        var fields = new Dictionary<string, string>
        {
            ["_handler"] = "edit-unit",
            ["Model.Price"] = "0",
            ["Model.Description"] = "A corner plot",
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(AntiforgeryField().Match(form).Groups[1].Value),
        };

        using var response = await client.PostAsync($"/staff/units/{FakeCatalogue.Plot1}/edit", new FormUrlEncodedContent(fields), cancellationToken);

        await Assert.That(TextOf(await response.Content.ReadAsStringAsync(cancellationToken))).Contains("Enter a price between £1 and £100,000,000.");
    }
}