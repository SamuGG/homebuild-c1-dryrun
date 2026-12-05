using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Stripe;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C8 Lab 1: a real <see cref="StripeClient"/> over a stub HTTP handler. It records the form each request would send to
/// Stripe and answers with a minimal Checkout Session, so tests check the adapter's real wire format without the network.
/// </summary>
public sealed class StubStripe : HttpMessageHandler
{
    public ConcurrentQueue<(string Path, IReadOnlyDictionary<string, string> Form, string? IdempotencyKey)> Requests { get; } = new();

    public void Install(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services => services.AddSingleton<IStripeClient>(
            new StripeClient("sk_test_stub", httpClient: new SystemNetHttpClient(new HttpClient(this)))));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var form = body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => p.Length > 1 ? WebUtility.UrlDecode(p[1]) : "");
        request.Headers.TryGetValues("Idempotency-Key", out var keys);
        Requests.Enqueue((request.RequestUri!.AbsolutePath, form, keys?.FirstOrDefault()));
        var id = $"cs_test_{Requests.Count}";
        var json = $$"""{"id":"{{id}}","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/{{id}}"}""";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
