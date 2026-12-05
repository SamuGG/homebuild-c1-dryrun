using System.Net;
using System.Text.RegularExpressions;
using HomeBuild.Web.Api;

namespace HomeBuild.Web.Tests;

/// <summary>C5 Lab 5 acceptance tests: the reservation form shows the API's answers and posts safely.</summary>
public sealed partial class FormTests
{
    private sealed class FakeReservations(ReservationResult result) : IReservationsClient
    {
        public int Calls;

        public Task<ReservationResult> ReserveAsync(Guid unitId, decimal deposit, string currency, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(result);
        }

        public Task<(Uri? CheckoutUrl, ApiProblem? Problem)> StartDepositPaymentAsync(Guid reservationId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> GetStateAsync(Guid reservationId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryField();

    private static HttpClient Buyer(WebFactory web)
    {
        var client = web.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Test-Role", "buyer");
        return client;
    }

    // Load the unit page as a browser would (antiforgery cookie and field), then post the form.
    private static async Task<HttpResponseMessage> PostReserveAsync(HttpClient client, string deposit, bool withToken = true)
    {
        var page = await client.GetStringAsync($"/units/{FakeCatalogue.Plot1}", TestContext.Current!.Execution.CancellationToken);
        var fields = new Dictionary<string, string>
        {
            ["_handler"] = "reserve",
            ["Model.Deposit"] = deposit,
            ["Model.AcceptTerms"] = "true",
        };
        if (withToken)
        {
            fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(AntiforgeryField().Match(page).Groups[1].Value);
        }

        return await client.PostAsync($"/units/{FakeCatalogue.Plot1}", new FormUrlEncodedContent(fields), TestContext.Current!.Execution.CancellationToken);
    }

    private static ApiProblem Problem(int status, string type, string title, string detail) =>
        new(status, type, title, detail, new Dictionary<string, string[]>());

    [Test]
    public async Task Invalid_deposit_shows_field_error_from_api(CancellationToken cancellationToken)
    {
        var reservations = new FakeReservations(new(null, Problem(422, "https://homebuild.dev/problems/deposit-rejected", "Deposit rejected", "The deposit must be between 12500 and 25000 GBP.")));
        await using var web = new WebFactory(new FakeCatalogue(), reservations);
        using var client = Buyer(web);

        using var response = await PostReserveAsync(client, "1000");
        var html = await response.Content.ReadAsStringAsync(cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        // The message sits in the deposit field's ValidationMessage (which always renders; test its text).
        await Assert.That(html).Contains("data-valmsg-for=\"Model.Deposit\" data-valmsg-replace=\"true\" class=\"text-red-800\">The deposit must be between 12500 and 25000 GBP.</div>");
        await Assert.That(reservations.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task Unit_already_reserved_shows_conflict_message(CancellationToken cancellationToken)
    {
        var reservations = new FakeReservations(new(null, Problem(409, "https://homebuild.dev/problems/unit-unavailable", "Unit unavailable", "The unit is Reserved.")));
        await using var web = new WebFactory(new FakeCatalogue(), reservations);
        using var client = Buyer(web);

        using var response = await PostReserveAsync(client, "20000");
        var html = await response.Content.ReadAsStringAsync(cancellationToken);

        await Assert.That(html).Contains("data-testid=\"form-summary\"");
        await Assert.That(html).Contains("Unit unavailable: The unit is Reserved. Someone reserved this home first.");
    }

    [Test]
    public async Task Form_post_without_antiforgery_token_is_rejected()
    {
        var reservations = new FakeReservations(new(Guid.NewGuid(), null));
        await using var web = new WebFactory(new FakeCatalogue(), reservations);
        using var client = Buyer(web);

        using var response = await PostReserveAsync(client, "20000", withToken: false);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(reservations.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task Successful_reservation_redirects_to_my_home()
    {
        var id = Guid.NewGuid();
        await using var web = new WebFactory(new FakeCatalogue(), new FakeReservations(new(id, null)));
        using var client = Buyer(web);

        using var response = await PostReserveAsync(client, "20000");

        // .NET 11: NavigateTo after a form post is a plain 302.
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That(response.Headers.Location!.OriginalString.Replace("http://localhost", "", StringComparison.Ordinal)).IsEqualTo($"/my-home?reservation={id}");
    }
}
