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

    private readonly ConcurrentDictionary<string, string> sessionsByKey = new();
    private readonly ConcurrentDictionary<string, string> refundsByKey = new();
    private int failRefunds;

    /// <summary>The next N refund calls answer 500, as an outage would.</summary>
    public int FailRefunds { get => failRefunds; set => failRefunds = value; }

    /// <summary>Distinct refunds "created".</summary>
    public int RefundsCreated => refundsByKey.Count;

    public IEnumerable<IReadOnlyDictionary<string, string>> RefundForms => Requests.Where(r => r.Path == "/v1/refunds").Select(r => r.Form);
    private int created;

    /// <summary>Distinct sessions "created" (requests with a repeated key don't count).</summary>
    public int SessionsCreated => sessionsByKey.Count;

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
        var key = keys?.FirstOrDefault();
        Requests.Enqueue((request.RequestUri!.AbsolutePath, form, key));
        if (request.RequestUri!.AbsolutePath == "/v1/refunds")
        {
            // C8 Lab 5: a refund, unique per idempotency key like everything else Stripe creates.
            if (failRefunds > 0 && Interlocked.Decrement(ref failRefunds) >= 0)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("""{"error":{"type":"api_error","message":"stub outage"}}""", Encoding.UTF8, "application/json"),
                };
            }

            var refund = key is null ? $"re_test_{Requests.Count}" : refundsByKey.GetOrAdd(key, _ => $"re_test_{Interlocked.Increment(ref created)}");
            var refundJson = $$"""{"id":"{{refund}}","object":"refund","status":"succeeded","amount":{{form.GetValueOrDefault("amount", "0")}},"payment_intent":"{{form.GetValueOrDefault("payment_intent")}}"}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(refundJson, Encoding.UTF8, "application/json") };
        }

        // Like Stripe: a repeated idempotency key returns the first object instead of creating another.
        var id = key is null ? $"cs_test_{Requests.Count}" : sessionsByKey.GetOrAdd(key, _ => $"cs_test_{Interlocked.Increment(ref created)}");
        var json = $$"""{"id":"{{id}}","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/{{id}}"}""";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
